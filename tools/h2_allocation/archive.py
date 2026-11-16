"""Replay frozen halftime rosters, commit daily forecasts, then open that day's separate labels."""
from collections import defaultdict
import hashlib
import json

from reference import METHODS, MODELS, REFERENCES, History, Observation, allocate, baseline, encode_seconds, input_score


FIRST_DAY = "2023-01-01"
YEARS = (2023, 2024, 2025, 2026)
COLUMNS = ("report_id,season,day,game_id,team_id,team_name,player_id,player_name,player_group,h1,"
           "history_games,b0_source,b1_source,b2_source,raw,allocated,is_common,reference_team,team_status")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def frozen_payloads(conn, table, hashes):
    queries = {
        "input": "SELECT hash,payload FROM ml.h2_snapshot_inputs WHERE hash=ANY(%s)",
        "target": "SELECT hash,payload FROM ml.h2_snapshot_targets WHERE hash=ANY(%s)",
    }
    result = {}
    for digest, value in conn.execute(queries[table], (hashes,)):
        require(hashlib.sha256(value.encode()).hexdigest() == digest, f"R03 {table} içeriği değişti: {digest}")
        result[digest] = json.loads(value)
    require(set(hashes) == result.keys(), f"R03 {table} kaydı eksik.")
    return result


def sources(conn, comparison):
    row = conn.execute("""
        SELECT c.source_run_id,c.settings,p.report_json::jsonb->>'snapshotRunId'
        FROM ml.h2_comparison_runs c JOIN ml.h2_performance_runs p ON p.id=c.source_run_id
        WHERE c.id=%s AND c.status='completed' AND p.status='completed'
    """, (comparison,)).fetchone()
    require(row and row[1].get('scope') == 'R09' and row[1].get("variantSets", {}).get("R09")
            == ["base","margin","role_margin","q4"], "Tamamlanmış R09/q4 karşılaştırması gerekli.")
    return dict(performanceRunId=str(row[0]), comparisonRunId=str(comparison), snapshotRunId=row[2],
                trainingCodeHash=row[1]["trainingCodeHash"], legacyCommit="a5c874d")


def archived_models(conn, comparison):
    result = {}
    for game, team, player, season, day, group, h1, encoded, count, has_variant in conn.execute("""
        SELECT game_id,team_id,player_id,season,day,player_group,h1,
               jsonb_object_agg(model,predictions->'q4')::text,count(*),bool_and(predictions ? 'q4')
        FROM ml.h2_comparison_rows WHERE run_id=%s AND step='R09'
        GROUP BY game_id,team_id,player_id,season,day,player_group,h1
    """, (comparison,)):
        values = json.loads(encoded, parse_float=str, parse_int=str)
        require(count == 4 and has_variant and set(values) == set(MODELS), "Eksik R09 model arşivi.")
        key = (game, team, player)
        require(key not in result, "Çelişkili R09 aday kaydı.")
        result[key] = ((season, day, group, h1), tuple(input_score(values[m]) for m in MODELS))
    return result


def group_of(starter, h1):
    if starter is True:
        return "starter"
    if starter is False and h1 is not None:
        return "bench_played" if h1 else "bench_zero"
    return "unknown"


def forecast_team(report, season, day, game, team, name, roster, stats, priors, franchise, learned):
    raw, provenance = {}, {}
    for player, (label, h1, starter, played) in roster.items():
        identity, models = learned.pop((game, team, player))
        group = group_of(starter, h1)
        require(identity == (season, day, group, h1), "R09 ve R03 devre girdileri uyuşmuyor.")
        refs, flags, count = baseline(h1, played, starter, stats.get(player), franchise, priors)
        raw[player] = dict(zip(METHODS, (*refs, *models), strict=True))
        provenance[player] = (label, group, h1, count, *flags)
    projected = {m: allocate({p: row[m] for p, row in raw.items()}) for m in METHODS}
    references_ready = all(projected[m] is not None for m in REFERENCES)
    common = all(v is not None for v in projected.values())
    status = "ready"
    if len(roster) < 5:
        status = "insufficient_candidates"
    elif not references_ready:
        status = "missing_reference_input"
    elif not common:
        status = "missing_model_forecast"
    rows = []
    for player in roster:
        # JSON numbers preserve the same fractional ranks as the exact projection (including ties).
        raw_json = "{" + ",".join(f'"{m}":{encode_seconds(raw[player][m])}' for m in METHODS) + "}"
        allocated = {m: scores[player] if scores is not None else None for m, scores in projected.items()}
        rows.append((report, season, day, game, team, name, player, *provenance[player],
                     raw_json, json.dumps(allocated), common, references_ready, status))
    return rows


def stage_day(conn, report, day, rows, exists):
    if not rows:
        raise ValueError(f"Boş devre kadrosu: {day}")
    with conn.transaction(), conn.cursor() as cur:
        table = "r11_day" if exists else "ml.h2_allocation_rows"
        with cur.copy(f"COPY {table} ({COLUMNS}) FROM STDIN") as writer:
            for row in rows:
                writer.write_row(row)
        if exists:
            # Partial forecasts are never supplemented with new values after viewing the outcomes.
            left = f"SELECT {COLUMNS} FROM r11_day"
            right = f"SELECT {COLUMNS} FROM ml.h2_allocation_rows WHERE report_id=%s AND day=%s"
            diff = f"SELECT EXISTS (({left} EXCEPT {right}) UNION ALL ({right} EXCEPT {left}))"
            require(not cur.execute(diff, (report, day, report, day)).fetchone()[0], "Kaydedilen günlük tahminler değişti.")


def replay(conn, report, source):
    learned = archived_models(conn, source["comparisonRunId"])
    franchises = dict(conn.execute("SELECT team_season_id,franchise_id FROM nba.team_seasons").fetchall())
    days = defaultdict(list)
    for season, day, game, home, away, ih, th in conn.execute("""
        SELECT season_end_year,game_date,game_id,home_team,away_team,input_hash,target_hash
        FROM ml.h2_snapshot_games WHERE run_id=%s AND exclusion_reason IS NULL
        ORDER BY game_date,game_id
    """, (source["snapshotRunId"],)):
        require(season in YEARS, "R03 sezon kapsamı hatalı.")
        days[season, day].append((game, home, away, ih, th))
    previous = {r[0] for r in conn.execute("SELECT DISTINCT day FROM ml.h2_allocation_rows WHERE report_id=%s", (report,))}
    conn.execute("CREATE TEMP TABLE r11_day (LIKE ml.h2_allocation_rows) ON COMMIT DELETE ROWS")
    history, labels, warmup, seen_years = History(), [], 0, set()
    for (season, day), games in days.items():
        score = day.isoformat() >= FIRST_DAY
        packets = frozen_payloads(conn, "input", [i[3] for i in games])
        stats, priors = history.before_day(season) if score else ({}, {})
        rosters, daily = {}, []
        for game, home, away, ih, _ in games:
            packet = packets[ih]
            require((packet["seasonEndYear"], packet["gameDate"], packet["gameId"]) == (season, day.isoformat(), game),
                    "R03 devre kimliği geçersiz.")
            names = {packet["homeTeamSeasonId"]: home, packet["awayTeamSeasonId"]: away}
            for p in packet["players"]:
                half = p["input"]["halftime"]
                team, player = p["teamSeasonId"], p["playerId"]
                key = (game, team)
                group = rosters.setdefault(key, {})
                require(team in names and player not in group, "Maç aday kimliği geçersiz.")
                group[player] = (p["playerName"], p["h1Seconds"], half["isStarter"],
                                 half["q1"]["participated"] is True or half["q2"]["participated"] is True)
            if score:
                for team, name in names.items():
                    daily.extend(forecast_team(report, season, day, game, team, name, rosters[(game,team)],
                                               stats, priors, franchises[team], learned))
        if score:
            stage_day(conn, report, day, daily, day in previous)
            if season not in seen_years:
                seen_years.add(season)
                print(f"{season}: günlük tahmin arşivleniyor.", flush=True)
        else:
            warmup += len(games)
        # All matches on the date cross the durable forecast boundary before any label is opened.
        targets = frozen_payloads(conn, "target", [i[4] for i in games])
        for game, _, _, _, th in games:
            expected = {(team, p) for (gid, team), group in rosters.items() if gid == game for p in group}
            for target in targets[th]:
                player, team, actual = target["playerId"], target["teamSeasonId"], target["h2Seconds"]
                expected.remove((team,player))
                q3, q4 = target["q3Seconds"], target["q4Seconds"]
                complete = q3 is not None and q4 is not None
                require(target["gameId"] == game and actual == (q3 + q4 if complete else None)
                        and all(v is None or 0 <= v <= 720 for v in (q3,q4)), "R03 süre hedefi geçersiz.")
                _, _, starter, played = rosters[game,team][player]
                active = played or bool(actual) or starter is True
                history.players[player].append(Observation(season, franchises[team], starter if active else None, actual))
                if score:
                    labels.append((game, team, player, actual))
            require(not expected, "R03 aday hedefi eksik.")
    require(not learned and seen_years == set(YEARS), "Tam R09/R03 sezon eşleşmesi başarısız.")
    return labels, warmup

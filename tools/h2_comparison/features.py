"""Inputs for the four-model comparison, reconstructed from one completed R08 publication.

R03 labels are carried separately in actualH2Seconds. Each current game's
features are evaluated before its day's observations are added to history.
Column order and scaling in R06–R08 match the original Ridge experiments.
"""
from collections import defaultdict
from hashlib import sha256
from itertools import groupby
import json

import brotli
import numpy as np
import pandas as pd


WINDOWS = (0, 5, 10, 20)
METRICS = "pts fgm fga fg3m fg3a ftm fta orb drb ast tov stl blk".split()
COUNTS = "twoAttempts twoMakes threeAttempts threeMakes ftAttempts ftMakes orb drb ast tov stl blk".split()
RAW = tuple(f"raw_{s}" for s in COUNTS)
DELTA = tuple(f"delta_{w}_{s}" for w in WINDOWS for s in COUNTS)
ROLE = ("starter", "starterUnknown", "roleFirst", "roleSecond", "roleOther")
CURRENT = ("currentH1", "zeroH1")
BASE = CURRENT + ROLE
CONTEXT = ("aheadPresent", "aheadAbsent", "aheadUnknown")
FOUL = ("oneFoul", "twoFouls", "threeFouls", "fourPlusFouls")
BASE08 = BASE + CONTEXT + FOUL
CARD = tuple(f"card_{w}_{key}" for w in WINDOWS for key in ("meanH1", "meanH2", "validH1", "validH2"))
TREND = tuple(f"trend_{w}_{key}" for w in (5, 10, 20) for key in ("slopeH1", "slopeH2", "validH1", "validH2"))
BASE05 = BASE + CARD
FAMILIES = {"shooting": COUNTS[:6], "handling": ("ast", "tov"),
            "rebounds": ("orb", "drb"), "defense": ("stl", "blk")}
VARIANTS = {
    "R04": {"history": ROLE + CARD, "h1": BASE05},
    "R05": {"base": BASE05, "trend": BASE05 + TREND,
            "context": BASE05 + TREND + CONTEXT + ("missingAhead",),
            "transfer": BASE05 + TREND + CONTEXT + ("missingAhead", "isTransfer", "teamAppearances")},
    "R06": {"base": BASE, "deviation": BASE + ("h1Delta",), "quarters": BASE + ("h1Delta", "quarterDelta")},
    "R07": {"base": BASE + CONTEXT, "linear": BASE + CONTEXT + ("totalFouls",),
            "categories": BASE08, "quarters": BASE08 + ("quarterFoulDelta",)},
    "R08": {"base": BASE08, "raw": BASE08 + RAW, "deviation": BASE08 + DELTA,
            "combined": BASE08 + RAW + DELTA,
            **{family: BASE08 + tuple(col for col in RAW + DELTA if col.rsplit("_", 1)[1] in stats)
               for family, stats in FAMILIES.items()}},
}
REFERENCE = {step: next(iter(variants)) for step, variants in VARIANTS.items()}

# For scored rows the exact pregame card expectations, Q1/Q2 minutes and
# foul counts have already been archived. October–December 2022 has only R03
# inputs. Read those same fields there to reproduce the training warm-up.
WARMUP_SQL = """
SELECT g.game_id, p->'playerId', p#>'{input,halftime,h1}',
       p#>'{input,halftime,q1,stats,secondsPlayed}', p#>'{input,halftime,q2,stats,secondsPlayed}',
       p#>'{input,halftime,q1,stats,pf}', p#>'{input,halftime,q2,stats,pf}',
       (SELECT jsonb_agg(jsonb_build_array(w->'size', w->'gamesPlayed', w#>'{h1,secondsPerGame}',
                  w#>'{h1,validGames}', (SELECT jsonb_object_agg(s.key, jsonb_build_array(
                  s.value->'perGame', s.value->'validGames')) FROM jsonb_each(w#>'{h1,stats}') s
                  WHERE s.key = ANY(%s))) ORDER BY (w->>'size')::int)
        FROM jsonb_array_elements(p#>'{input,card,windows}') w)
FROM ml.h2_snapshot_games g JOIN ml.h2_snapshot_inputs i ON i.hash=g.input_hash
CROSS JOIN LATERAL jsonb_array_elements(i.payload::jsonb->'players') p
WHERE g.run_id=%s AND g.game_id=ANY(%s) AND g.exclusion_reason IS NULL
"""
SOURCE_SQL = """
SELECT h.source_run_id, f.source_run_id, d.source_run_id, t.source_run_id,
       d.history_window, d.min_games, h.card_window
FROM ml.h2_performance_runs h
JOIN ml.h2_foul_runs f ON h.source_run_id=f.id
JOIN ml.h2_deviation_runs d ON f.source_run_id=d.id
JOIN ml.h2_trend_analysis_runs t ON d.source_run_id=t.id
WHERE h.id=%s AND h.status='completed' AND f.status='completed'
 AND d.status='completed' AND t.status='completed'
"""


def _unpack(record):
    digest, compressed = record
    if sha256(compressed).hexdigest() != digest:
        raise ValueError("Kaynak arşivin içerik özeti uyuşmuyor.")
    return json.loads(brotli.decompress(compressed))


def _forecast_index(rows):
    result = {(f["gameId"], f["playerId"]): f for f in rows}
    if len(result) != len(rows):
        raise ValueError("Arşivde tekrarlanan bir oyuncu-maç var.")
    return result


def _player_group(starter, h1):
    if starter is True:
        return "starter"
    if starter is False and h1 is not None:
        return "bench_zero" if h1 == 0 else "bench_played"
    return "unknown"


def _counts(v):
    return np.asarray([v[2]-v[4], v[1]-v[3], v[4], v[3], v[6], v[5], *v[7:]], dtype=float)


def _scaled(value, scale=720):
    return np.nan if value is None else value / scale


def _difference(a, b):
    return None if a is None or b is None else a - b


def _expectation(h1, window, played, transferred):
    size, played_count, mean_seconds, seconds_count, stats = window
    matched = played[-size:] if size else played
    expected = []
    for k, key in enumerate(METRICS):
        value, valid = (stats or {}).get(key, (None, None))
        if not transferred and value is not None and mean_seconds is not None and valid == seconds_count == played_count:
            time = mean_seconds * played_count
            total = value * played_count
        else:
            prior = [(h, s[k]) for h, s in matched if h is not None and np.isfinite(s[k])]
            time = sum(h for h, _ in prior)
            total = sum(v for _, v in prior)
        expected.append(0 if h1 == 0 else h1 * total / time if h1 is not None and time >= 720 else np.nan)
    return np.asarray(expected)


def _slope(history, index):
    pairs = [(i, r[index]) for i, r in enumerate(history) if r[index] is not None]
    n = len(pairs)
    if n < 2:
        return 0., n
    x = sum(i for i, _ in pairs)
    y = sum(v for _, v in pairs)
    xx = sum(i*i for i, _ in pairs)
    xy = sum(i*v for i, v in pairs)
    return (n*xy - x*y) / ((n*xx - x*x)*720.), n


def _role(player, charts, rosters):
    team = player["teamSeasonId"]
    placements = player["positions"]
    if not placements:
        return "unranked", "unknown", 0
    order = {p: i for i, p in enumerate(("PG", "SG", "SF", "PF", "C"))}
    pos = min(placements, key=lambda p: (p["rank"], order.get(p["positionCode"], 5), p["positionCode"]))
    rank = pos["rank"]
    if rank == 1:
        return "first", "not_applicable", 0
    role = "second" if rank == 2 else "other"
    ahead = {(p["rank"], p["playerId"]) for p in charts[team]
             if p["positionCode"] == pos["positionCode"] and 1 <= p["rank"] < rank}
    if len({r for r, _ in ahead}) != rank-1 or len({p for _, p in ahead}) != rank-1 or len(ahead) != rank-1:
        return role, "unknown", 0
    missing = sum(p not in rosters[team] for _, p in ahead)
    return role, "absent" if missing else "present", missing


def _as_array(values):
    return np.asarray(values, dtype=float)


def _performance(values, expected):
    raw = _counts(values)
    delta = np.concatenate([_counts(values - e) for e in expected])
    return dict(zip(RAW + DELTA, np.concatenate((raw, delta)), strict=True))


def _card_features(windows, day):
    values = {}
    if tuple(w["size"] for w in windows) != WINDOWS:
        raise ValueError("Kart pencereleri eksik.")
    for w in windows:
        if w["latestObservedDate"] is not None and w["latestObservedDate"] >= day:
            raise ValueError("Oyuncu kartı aynı gün veya sonraki günleri içeriyor.")
        # A zero placeholder is always accompanied by the valid observation count.
        for half in ("H1", "H2"):
            key = half.lower()
            values[f"card_{w['size']}_valid{half}"] = w[key + "ValidGames"]
            values[f"card_{w['size']}_mean{half}"] = (w[key + "SecondsPerGame"] or 0.) / 720.
    return values


def _trend_features(history):
    values = {}
    for size in (5, 10, 20):
        window = history[-size:]
        for index, key in enumerate(("H1", "H2")):
            slope, count = _slope(window, index)
            values[f"trend_{size}_slope{key}"] = slope
            values[f"trend_{size}_valid{key}"] = count
    return values


def _archive_columns(step, forecast, keys):
    return {f"archived_{step}_{variant}": forecast.get(field + "Seconds")
            for variant, field in keys.items()}


def _build_frame(conn, games, snapshot_id, f05, f06, f07, packets, min_games, history_window):
    records = []
    histories = {}
    sort_key = lambda g: (g["gameDate"], g["gameId"])
    for day, day_games in groupby(sorted(games, key=sort_key), key=lambda g: g["gameDate"]):
        day_games = list(day_games)
        warm_ids = [g["gameId"] for g in day_games if not g["isScored"]]
        warm = {}
        if warm_ids:
            for g, p, *data in conn.execute(WARMUP_SQL, (METRICS, snapshot_id, warm_ids)):
                warm[g, p] = data
        pending = []
        for game in day_games:
            gid = game["gameId"]
            scored = game["isScored"]
            charts = {c["teamSeasonId"]: c["placements"] for c in game["depthCharts"]}
            rosters = defaultdict(set)
            for p in game["players"]:
                rosters[p["teamSeasonId"]].add(p["playerId"])
            f08 = _forecast_index(_unpack(packets.pop(gid))) if scored else {}
            for p in sorted(game["players"], key=lambda p: p["playerId"]):
                pid, team, h1, actual = (p[k] for k in ("playerId", "teamSeasonId", "h1Seconds", "h2Seconds"))
                key = (gid, pid)
                starter = p["isStarter"]
                previous_team, history, played, moved = histories.get(pid, (team, [], [], False))
                if previous_team != team:
                    history, played, moved = [], [], True
                role, context, missing = _role(p, charts, rosters)
                archive = {}
                r04 = r05 = margin = None
                transfer = moved
                if scored:
                    tr, dev, foul, perf = f05.pop(key), f06.pop(key), f07.pop(key), f08.pop(key)
                    if any(f["gameDate"] != day or f["teamSeasonId"] != team or f["h1Seconds"] != h1
                           for f in (tr, dev, foul, perf)) or (role, context, missing) != (tr["role"], tr["context"], tr["missingAhead"]):
                        raise ValueError(f"Arşivlerdeki oyuncu girdileri uyuşmuyor: {key}")
                    q1, q2 = dev["q1Seconds"], dev["q2Seconds"]
                    pf, pf1, pf2 = foul["h1Pf"], foul["q1Pf"], foul["q2Pf"]
                    raw = _as_array(perf["observed"])
                    if tuple(w["size"] for w in perf["windows"]) != WINDOWS:
                        raise ValueError("R08 kart sırası geçersiz.")
                    expected = [_as_array(w["expected"]) for w in perf["windows"]]
                    r04, r05 = tr["r04Seconds"], tr["blendedSeconds"]
                    transfer, margin = tr["isTransfer"], perf["margin"]
                    archive.update(_archive_columns("R06", dev, {"base": "raw", "deviation": "deviation", "quarters": "quarters"}))
                    archive.update(_archive_columns("R07", foul, {"base": "raw", "linear": "linear", "categories": "category", "quarters": "quarters"}))
                    archive.update(_archive_columns("R08", perf, {k: k for k in VARIANTS["R08"]}))
                else:
                    stats, q1, q2, pf1, pf2, windows = warm.pop(key)
                    pf = stats["pf"]
                    raw = _as_array([stats[k] for k in METRICS])
                    expected = [_expectation(h1, w, played, moved) for w in windows]

                prior_h1 = [h for h, _ in history[-history_window:] if h is not None]
                expected_h1 = sum(prior_h1) / len(prior_h1) if len(prior_h1) >= min_games else None
                card = p["card"]
                if card["asOfDateExclusive"] != day or scored != (day >= "2023-01-01"):
                    raise ValueError("Geçersiz tarih kesimi.")
                row = dict(gameId=gid, playerId=pid, playerName=p["playerName"], teamSeasonId=team, seasonEndYear=game["seasonEndYear"],
                           gameDate=day, isScored=scored, group=_player_group(starter, h1), margin=margin, h1Seconds=h1,
                           actualH2Seconds=actual, r04Seconds=r04, r05Seconds=r05, currentH1=_scaled(h1),
                           zeroH1=h1 == 0, starter=starter is True, starterUnknown=starter is None, roleFirst=role == "first",
                           roleSecond=role == "second", roleOther=role == "other", aheadPresent=context == "present",
                           aheadAbsent=context == "absent", aheadUnknown=context == "unknown", missingAhead=missing,
                           isTransfer=transfer, teamAppearances=len(history), h1Delta=_scaled(_difference(h1, expected_h1)),
                           quarterDelta=_scaled(_difference(q2, q1)), totalFouls=_scaled(pf, 3),
                           quarterFoulDelta=_scaled(_difference(pf2, pf1), 3))
                row.update(dict(zip(FOUL, [np.nan]*4 if pf is None else [pf == 1, pf == 2, pf == 3, pf >= 4], strict=True)))
                row.update(_card_features(card["windows"], day))
                row.update(_trend_features(history))
                row.update(_performance(raw, expected))
                row.update(archive)
                records.append(row)
                pending.append((pid, team, h1, actual, raw, moved))
            if f08:
                raise ValueError("R08 kaynağında eşleşmeyen aday var.")
        if warm:
            raise ValueError("Eşleşmeyen hazırlık oyuncuları var.")
        # The same-day labels and appearances become history only after all rows have been projected.
        for pid, team, h1, actual, raw, moved in pending:
            if pid not in histories or histories[pid][0] != team:
                histories[pid] = team, [], [], moved
            _, history, played, _ = histories[pid]
            history.append((h1, actual))
            if (h1 or 0) > 0 or (actual or 0) > 0:
                played.append((h1, raw))

    if f05 or f06 or f07 or packets:
        raise ValueError("Bazı tahminler R03 kadrosuyla eşleşmedi.")
    return pd.DataFrame.from_records(records)


def load_season(conn, year, source_run_id):
    """Read one immutable R08 source chain using an open psycopg3 connection."""
    if year not in (2023, 2024, 2025, 2026):
        raise ValueError("Geçersiz sezon.")
    source = conn.execute(SOURCE_SQL, (source_run_id,)).fetchone()
    if not source or source[-1] != "all":
        raise ValueError("Dört kart penceresini kullanan yayımlanmış bir R08 kaydı gerekiyor.")
    foul, deviation, trend, snapshot, history_window, min_games, _ = source
    data_row = conn.execute("""
        SELECT a.hash,a.compressed_games FROM ml.h2_role_season_data a
        JOIN ml.h2_trend_analysis_seasons t ON t.data_hash=a.hash
        WHERE t.run_id=%s AND t.season_end_year=%s AND a.source_run_id=%s
    """, (trend, year, snapshot)).fetchone()
    if not data_row:
        raise ValueError("Dondurulmuş R03 sezonu bulunamadı.")
    season = _unpack(data_row)
    if (season["seasonEndYear"], season["sourceRunId"], season["version"]) != (year, str(snapshot), "r04-season-v1"):
        raise ValueError("R03 arşiv kimliği uyuşmuyor.")
    games = [g for g in season["games"] if g["exclusionReason"] is None]
    indices = []
    for table, run in (("h2_trend_analysis_seasons", trend), ("h2_deviation_seasons", deviation), ("h2_foul_seasons", foul)):
        record = conn.execute(f"SELECT forecast_hash,forecasts FROM ml.{table} WHERE run_id=%s AND season_end_year=%s",
                              (run, year)).fetchone()
        indices.append(_forecast_index(_unpack(record)))
    packets = {g: (digest, bytes(packet)) for g, digest, packet in conn.execute("""
        SELECT game_id,forecast_hash,forecasts FROM ml.h2_performance_games
        WHERE run_id=%s AND season_end_year=%s
    """, (source_run_id, year))}
    season_hash = sha256("\n".join(f"{g}:{packets[g][0]}" for g in sorted(packets)).encode()).hexdigest()
    expected = conn.execute("SELECT forecast_hash FROM ml.h2_performance_seasons WHERE run_id=%s AND season_end_year=%s",
                            (source_run_id, year)).fetchone()
    if expected is None or expected[0] != season_hash:
        raise ValueError("R08 maç listesi geçersiz.")
    return _build_frame(conn, games, snapshot, *indices, packets, min_games, history_window)

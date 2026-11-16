"""Independently audit the R11 reference history, stored forecasts, allocation and published errors."""
import argparse
from bisect import bisect_left
from collections import defaultdict
from itertools import groupby
import json
from math import isclose
from pathlib import Path
from statistics import fmean
from uuid import UUID

import psycopg


REFS = ("b0", "b1", "b2")
MODELS = ("ridge", "random_forest", "catboost", "ebm")
METHODS = REFS + MODELS

INPUTS = """
WITH snapshots AS MATERIALIZED (
    SELECT g.season_end_year AS season,g.game_date AS day,g.game_id,i.payload AS input,t.payload AS target
    FROM ml.h2_snapshot_games g JOIN ml.h2_snapshot_inputs i ON i.hash=g.input_hash
    JOIN ml.h2_snapshot_targets t ON t.hash=g.target_hash
    WHERE g.run_id=%s AND g.exclusion_reason IS NULL
), inputs AS (
    SELECT season,day,game_id,(p->>'teamSeasonId')::bigint AS team,(p->>'playerId')::bigint AS player,
           (p->>'h1Seconds')::int AS h1,(p#>>'{input,halftime,isStarter}')::bool AS starter,
           ((p#>>'{input,halftime,q1,participated}')::bool IS TRUE OR
            (p#>>'{input,halftime,q2,participated}')::bool IS TRUE) AS played
    FROM snapshots CROSS JOIN LATERAL jsonb_array_elements(input::jsonb->'players') p
), outcomes AS (
    SELECT game_id,(p->>'teamSeasonId')::bigint AS team,(p->>'playerId')::bigint AS player,
           (p->>'q3Seconds')::int+(p->>'q4Seconds')::int AS actual
    FROM snapshots CROSS JOIN LATERAL jsonb_array_elements(target::jsonb) p
)
SELECT season,day,game_id,team,player,h1,starter,played,actual,ts.franchise_id
FROM inputs JOIN outcomes USING(game_id,team,player) JOIN nba.team_seasons ts ON ts.team_season_id=team
ORDER BY season,day,game_id,team,player
"""


def require(ok, message):
    if not ok:
        raise ValueError(message)


def same(x, y):
    if x is None or y is None:
        return x is y
    return isclose(float(x), float(y), rel_tol=1e-11, abs_tol=1e-7)


def check_history(conn, report, snapshot):
    # For each game date, seek back into the complete source timeline (never include that day).
    # Read R03 H1 and quarter targets separately from the published reference record.
    history = defaultdict(list)
    dates = defaultdict(list)
    source = {}
    for year, day, game, team, player, h1, starter, played, actual, franchise in conn.execute(INPUTS, (snapshot,)):
        key = game, team, player
        require(key not in source, f"Tekrarlı R03 oyuncu-maç: {key}")
        source[key] = h1, starter, played, actual, franchise
        history[player].append((year, actual, starter if played or (actual or 0) > 0 else None, franchise))
        dates[player].append(day)

    rows = conn.execute("""
        SELECT season,day,game_id,team_id,player_id,h1,actual,history_games,b0_source,b1_source,b2_source,raw
        FROM ml.h2_allocation_rows WHERE report_id=%s ORDER BY season,day,game_id,team_id,player_id
    """, (report,)).fetchall()
    for (year, day), current in groupby(rows, key=lambda r: r[:2]):
        stats, pools = {}, defaultdict(list)
        for player, games in history.items():
            end = bisect_left(dates[player], day)
            prior = [g for g in games[max(0, end - 10):end] if g[0] in (year-1, year)]
            if not prior:
                continue
            actuals = [g[1] for g in prior if g[1] is not None]
            starts = [g[2] for g in prior if g[2] is not None]
            role = 2 * sum(starts) >= len(starts) if starts else None
            stats[player] = (actuals, role, sum(g[0] == year and g[1] is not None for g in prior))
            if len(actuals) >= 5 and role is not None:
                pools[role].append((prior[-1][3], fmean(actuals)))

        for _, _, game, team, player, h1, actual, count, source0, source1, source2, raw in current:
            known_h1, starter, played, known_actual, franchise = source[game, team, player]
            require((h1, actual) == (known_h1, known_actual), f"Devre veya H2 kaynak eşleşmesi: {game}/{player}")
            past, role, current_n = stats.get(player, ([], None, 0))
            n = len(past)
            b0 = h1
            s0 = "h1" if h1 is not None else "h1_unavailable"
            if h1 == 0 and starter is not True and (played or any(p > 0 for p in past)):
                b0, s0 = 120, "bench_role_prior"
            b1, s1 = b0, "insufficient_history_b0"
            if n >= 5:
                b1 = fmean(past)
                s1 = "history_current" if n == current_n else "history_mixed" if current_n else "history_prior_season"
            elif role is not None:
                league = pools[role]
                local = [v for f, v in league if f == franchise]
                peers = local if len(local) >= 2 else [v for _, v in league]
                if len(peers) >= 2:
                    b1 = (sum(past) + (5 - n)*fmean(peers)) / 5
                    s1 = "history_shrunk_team_role" if len(local) >= 2 else "history_shrunk_league_role"
            if s1 == "insufficient_history_b0":
                b2, s2 = b0, s1
            else:
                b2, s2 = (0.75*h1 + 0.25*b1, "blend") if h1 is not None else (b1, "missing_h1_b1")
            require((count, source0, source1, source2) == (n, s0, s1, s2) and
                    all(same(raw.get(k), expected) for k, expected in zip(REFS, (b0, b1, b2))),
                    f"Geçmiş/H1 referansı farklı: {game}/{player} (n={n}, {s0}, {s1}, {s2}).")
    return len(rows)


def check_forecasts(conn, report, source):
    total, correct = conn.execute("""
        SELECT count(*),count(*) FILTER (WHERE (a.raw->>c.model)::numeric IS NOT DISTINCT FROM (c.predictions->>'q4')::numeric
            AND a.actual IS NOT DISTINCT FROM c.actual AND a.player_group=c.player_group AND a.day=c.day)
        FROM (SELECT * FROM ml.h2_allocation_rows WHERE report_id=%s) a FULL JOIN (SELECT * FROM ml.h2_comparison_rows
          WHERE run_id=%s AND step='R09') c ON a.game_id=c.game_id AND a.team_id=c.team_id AND a.player_id=c.player_id
    """, (report, source)).fetchone()
    require(total == correct, "R09 tahminleri veya oyuncu-maç anahtarları uyuşmuyor.")
    return total


def check_budgets(conn, report):
    # For an integer least-squares optimum, moving one second from any donor to any
    # receiver must not reduce squared error. For residual d=allocated-raw this
    # condition is max(d among donors)-min(d among receivers) <= 1.
    data = conn.execute("""
        WITH allocations AS (
          SELECT game_id,team_id,player_id,value.key AS method,(value.value)::int AS a,
            (raw->>value.key)::numeric AS r,count(*) OVER(PARTITION BY game_id,team_id,value.key) AS n,
            count(value.value) OVER(PARTITION BY game_id,team_id,value.key) AS valued
          FROM ml.h2_allocation_rows CROSS JOIN LATERAL jsonb_each_text(allocated) value
          WHERE report_id=%s
        ), teams AS (
          SELECT method,game_id,team_id,sum(a) AS total,min(a) AS low,max(a) AS high,min(n) AS candidates,
            min(valued) AS valued,count(*) FILTER(WHERE a IS NOT NULL AND r IS NULL) AS missing_raw,
            max(a-r) FILTER(WHERE a>0) - min(a-r) FILTER(WHERE a<1440) AS residual_gap,
            (array_agg(player_id ORDER BY a-r DESC,player_id DESC) FILTER(WHERE a>0))[1] AS donor,
            (array_agg(player_id ORDER BY a-r,player_id) FILTER(WHERE a<1440))[1] AS recipient
          FROM allocations GROUP BY method,game_id,team_id
        )
        SELECT method,count(*) FILTER(WHERE valued>0),count(*) FILTER(WHERE valued>0 AND
           (valued<>candidates OR total<>7200 OR low<0 OR high>1440 OR missing_raw>0
             OR residual_gap>1 OR (residual_gap=1 AND donor>recipient)))
        FROM teams GROUP BY method
    """, (report,)).fetchall()
    require(set(row[0] for row in data) == set(METHODS) and all(r[2] == 0 and r[1] > 0 for r in data),
            f"Takım bütçesi/sınırları veya en küçük kareli dağıtım uyuşmuyor: {data}")
    return {method: teams for method, teams, _ in data}


def check_slices(conn, report):
    rows = conn.execute("""
        WITH errors AS (
            SELECT season,player_group,game_id,p.key AS method,abs(p.value::float8-actual) AS ae,
                abs((allocated->>p.key)::float8-actual) AS final_ae,p.value::float8-actual AS bias,
                (allocated->>p.key)::float8-actual AS final_bias,abs((raw->>'b2')::float8-actual) AS b2_ae,
                abs((allocated->>'b2')::float8-actual) AS final_b2_ae
            FROM ml.h2_allocation_rows CROSS JOIN LATERAL jsonb_each_text(raw) AS p
            WHERE report_id=%s AND is_common
        ), by_game AS (
            SELECT coalesce(season,0) AS season,coalesce(player_group,'all') AS role,method,game_id,count(*) AS n,
                sum(ae) AS ae,sum(final_ae) AS final_ae,sum(bias) AS bias,sum(final_bias) AS final_bias,
                sum(ae-final_ae) AS gain,sum(b2_ae-ae) AS raw_vs_b2,sum(final_b2_ae-final_ae) AS vs_b2
            FROM errors GROUP BY method,game_id,CUBE(season,player_group)
        ), paired AS (
            SELECT *,sum(gain) OVER cell/sum(n) OVER cell AS gain_mean,
                sum(vs_b2) OVER cell/sum(n) OVER cell AS b2_mean
            FROM by_game WINDOW cell AS (PARTITION BY season,role,method)
        )
        SELECT season,role,method,sum(n)::integer AS n,count(*)::integer AS games,
            sum(ae)/sum(n),sum(final_ae)/sum(n),sum(bias)/sum(n),sum(final_bias)/sum(n),
            max(gain_mean),sum(raw_vs_b2)/sum(n),max(b2_mean),
            CASE WHEN count(*)>1 THEN 1.95996398454*sqrt(count(*)::float8/(count(*)-1)*
                sum(power(gain-n*gain_mean,2)))/sum(n) END,
            CASE WHEN count(*)>1 THEN 1.95996398454*sqrt(count(*)::float8/(count(*)-1)*
                sum(power(vs_b2-n*b2_mean,2)))/sum(n) END
        FROM paired GROUP BY season,role,method
    """, (report,)).fetchall()
    expected = {(y,g,m): values for y,g,m,*values in rows}
    cells = conn.execute("SELECT season,player_group,metrics FROM ml.h2_allocation_slices WHERE report_id=%s", (report,)).fetchall()
    require({(s,g) for s,g,_ in cells} == {(s,g) for s in (0,2023,2024,2025,2026)
            for g in ("all","starter","bench_played","bench_zero","unknown")}, "Eksik sezon/rol filtresi.")
    checked = 0
    for season,group,cell in cells:
        require({m["id"] for m in cell["methods"]} == set(METHODS), "Dilimde yedi yöntem bekleniyor.")
        for method in cell["methods"]:
            key = season, group, method["id"]
            values = expected.pop(key, None)
            if values is None:
                require(cell["common"] == 0 and method["rawMaeSeconds"] is None and method["allocatedMaeSeconds"] is None,
                        f"Örneksiz sonuç sıfır hataya dönüştü: {key}")
                continue
            n,games,mae,alloc_mae,bias,alloc_bias,gain,raw_vs,b2_gain,radius,b2_radius = values
            require((cell["common"],cell["games"]) == (n,games), f"Ortak payda: {key}")
            want = dict(rawMaeSeconds=mae, allocatedMaeSeconds=alloc_mae, rawBiasSeconds=bias, allocatedBiasSeconds=alloc_bias,
                        allocationGainSeconds=gain, rawGainVsB2Seconds=raw_vs, gainVsB2Seconds=b2_gain,
                        allocationLow95Seconds=None if radius is None else gain-radius,
                        allocationHigh95Seconds=None if radius is None else gain+radius,
                        low95VsB2Seconds=None if b2_radius is None else b2_gain-b2_radius,
                        high95VsB2Seconds=None if b2_radius is None else b2_gain+b2_radius)
            require(all(same(method[k],v) for k,v in want.items()), f"Hata veya maç bazlı aralık uyuşmuyor: {key}")
            checked += 1
    require(not expected, "Arşivde eksik yöntem karşılaştırması bulundu.")
    return checked


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--report-id", type=UUID, required=True)
    parser.add_argument("--snapshot-id", type=UUID, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    with psycopg.connect("") as conn:
        conn.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY")
        record = conn.execute("SELECT source_run_id FROM ml.h2_allocation_reports WHERE id=%s AND document IS NOT NULL",
                              (args.report_id,)).fetchone()
        require(record, "Yayımlanmış R11 raporu bulunamadı.")
        source = record[0]
        player_games = check_history(conn, args.report_id, args.snapshot_id)
        print(f"{player_games} oyuncu-maç için H1, geçmiş, B0/B1/B2 ve H2 doğrulandı.", flush=True)
        forecasts = check_forecasts(conn, args.report_id, source)
        require(forecasts == player_games*len(MODELS), "Dört modelde oyuncu-maç arşivi eksik.")
        budgets = check_budgets(conn, args.report_id)
        cells = check_slices(conn, args.report_id)
    evidence = dict(reportId=str(args.report_id), comparisonRunId=str(source), snapshotRunId=str(args.snapshot_id),
                    checkedReferencePlayerGames=player_games, checkedRawModelSlots=forecasts,
                    checkedAllocationTeamsByMethod=budgets, checkedNonemptyMethodSlices=cells)
    args.output.write_text(json.dumps(evidence, indent=2) + "\n")
    print(json.dumps(evidence), flush=True)


if __name__ == "__main__":
    main()

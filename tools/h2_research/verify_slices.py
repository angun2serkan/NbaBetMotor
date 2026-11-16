"""Audit the six immutable R10 reports directly against archived player-game predictions."""
import argparse
import json
import math
from pathlib import Path
from uuid import UUID

import psycopg


EXPECTED = {"R04": ("history", "h1"), "R05": ("base", "transfer"), "R06": ("base", "quarters"),
            "R07": ("base", "quarters"), "R08": ("base", "raw"), "R09": ("base", "q4")}
MODELS = ("ridge", "random_forest", "catboost", "ebm")
YEARS = (0, 2023, 2024, 2025, 2026)
ROLES = ("all", "starter", "bench_played", "bench_zero", "unknown")

# Independent SQL implementation. All of a step's variants and models must be available
# for a player-game. Bins are assigned from the unrounded, archived halftime forecast.
AUDIT_QUERY = """
WITH available AS (
    SELECT game_id,player_id FROM ml.h2_comparison_rows
    WHERE run_id=%(run)s AND step=%(step)s
    GROUP BY game_id,player_id HAVING count(DISTINCT model)=4
      AND bool_and(actual IS NOT NULL AND jsonb_strip_nulls(predictions) ?& %(variants)s::text[])
), sample AS (
    SELECT model,season,player_group,game_id,actual,
           (predictions->>%(variant)s)::float8 AS pred,(predictions->>%(base)s)::float8 AS base
    FROM ml.h2_comparison_rows JOIN available USING (game_id,player_id)
    WHERE run_id=%(run)s AND step=%(step)s
), binned AS (
    SELECT *,least(11,floor(pred/120)::int)*120 AS lower_bound FROM sample
), game_totals AS (
    SELECT model,coalesce(season,0) AS year,coalesce(player_group,'all') AS role,
           coalesce(lower_bound,-1) AS band,game_id,count(*) AS n,sum(actual) AS actual,
           sum(pred) AS pred,sum(pred-actual) AS bias,sum(abs(pred-actual)) AS ae,
           sum(abs(base-actual)-abs(pred-actual)) AS gain
    FROM binned GROUP BY model,game_id,CUBE(season,player_group,lower_bound)
), means AS (
    SELECT *,sum(bias) OVER cell / sum(n) OVER cell AS mean_bias,
             sum(gain) OVER cell / sum(n) OVER cell AS mean_gain
    FROM game_totals WINDOW cell AS (PARTITION BY model,year,role,band)
)
SELECT model,year,role,band,sum(n)::int AS count,count(*)::int AS games,
       sum(pred)/sum(n),sum(actual)::float8/sum(n),max(mean_bias),sum(ae)/sum(n),max(mean_gain),
       CASE WHEN count(*)>1 THEN 1.95996398454*sqrt(count(*)::float8/(count(*)-1)*
                 sum(power(bias-n*mean_bias,2)))/sum(n) END,
       CASE WHEN count(*)>1 THEN 1.95996398454*sqrt(count(*)::float8/(count(*)-1)*
                 sum(power(gain-n*mean_gain,2)))/sum(n) END
FROM means GROUP BY model,year,role,band
"""


def require(condition, message):
    if not condition:
        raise ValueError(message)


def check_fields(record, expected, where):
    for field, wanted in expected.items():
        actual = record[field]
        ok = actual is None if wanted is None else actual is not None and math.isclose(actual, wanted, abs_tol=1e-6)
        require(ok, f"{where}: {field} {actual} / {wanted}")


def bounds(mean, radius):
    if radius is None:
        return None, None
    return mean - radius, mean + radius


def verify_step(conn, report_id, run_id, step, doc):
    base, variant = EXPECTED[step]
    require(doc["baseVariant"] == base and doc["primaryVariant"] == variant, f"{step}: sürüm uyuşmuyor.")
    variants, = conn.execute("SELECT settings->'variantSets'->%s FROM ml.h2_comparison_runs WHERE id=%s AND status='completed'",
                             (step, run_id)).fetchone()
    sql = conn.execute(AUDIT_QUERY, dict(run=run_id, step=step, variants=variants, base=base, variant=variant))
    expected = {(model, year, role, band): values for model, year, role, band, *values in sql}
    saved = {(m, y, r): row for m, y, r, row in conn.execute(
        "SELECT model,season,player_group,metrics FROM ml.h2_research_slices WHERE report_id=%s", (report_id,))}
    slices = bins = 0
    for model in MODELS:
        for year in YEARS:
            for role in ROLES:
                key = model, year, role
                cell = saved.pop(key, None)
                require(cell is not None, f"{step}/{key}: beklenen filtre kaydedilmemiş.")
                total = expected.pop((*key, -1), None)
                where = f"{step}/{key}"
                if total:
                    n, games, _, _, bias, mae, gain, _, radius = total
                    low, high = bounds(gain, radius)
                    check_fields(cell, dict(common=n, games=games, biasSeconds=bias, maeSeconds=mae, gainSeconds=gain,
                                            low95Seconds=low, high95Seconds=high), where)
                    slices += 1
                else:
                    check_fields(cell, dict(common=0, games=0, biasSeconds=None, maeSeconds=None, gainSeconds=None,
                                            low95Seconds=None, high95Seconds=None), where)
                seen = set()
                for point in cell["calibration"]:
                    band = point["fromSeconds"]
                    require(band in range(0,1440,120) and point["toSeconds"] == band + 120 and band not in seen,
                            f"{where}: geçersiz dakika aralığı.")
                    seen.add(band)
                    row = expected.pop((*key, band), None)
                    if row is None:
                        check_fields(point, dict(count=0, games=0, predictedSeconds=None, actualSeconds=None,
                                                 maeSeconds=None, biasSeconds=None, low95Seconds=None, high95Seconds=None),
                                     f"{where}/{band}")
                        continue
                    cnt, n_games, pred, actual, bias, mae, _, radius, _ = row
                    low, high = bounds(bias, radius)
                    check_fields(point, dict(count=cnt,games=n_games,predictedSeconds=pred,actualSeconds=actual,
                                             biasSeconds=bias,maeSeconds=mae,low95Seconds=low,high95Seconds=high),
                                 f"{where}/{band}")
                    bins += 1
                require(len(seen) == 12, f"{where}: bazı aralıklar kaydedilmemiş.")
    require(not expected and not saved, f"{step}: eksik ya da fazla dilim.")
    return dict(step=step, reportId=str(report_id), checkedSlices=len(MODELS)*len(YEARS)*len(ROLES),
                checkedNonemptySlices=slices, checkedNonemptyBins=bins)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--publication-id", required=True, type=UUID)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    evidence = []
    with psycopg.connect("") as conn:
        reports = conn.execute("SELECT id,source_run_id,step,document FROM ml.h2_published_research_reports "
                               "WHERE publication_id=%s ORDER BY question_id", (args.publication_id,)).fetchall()
        require([r[2] for r in reports] == list(EXPECTED), "Altı rapor aynı yayında bulunmalıdır.")
        for report in reports:
            result = verify_step(conn, *report)
            evidence.append(result)
            print(result, flush=True)
    args.output.write_text(json.dumps(dict(publicationId=str(args.publication_id), reports=evidence,
        checkedNonemptySlices=sum(r["checkedNonemptySlices"] for r in evidence),
        checkedNonemptyBins=sum(r["checkedNonemptyBins"] for r in evidence)), indent=2) + "\n")


if __name__ == "__main__":
    main()

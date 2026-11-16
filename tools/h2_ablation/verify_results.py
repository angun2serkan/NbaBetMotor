"""Recompute published R12 metrics from durable daily forecasts and R11, without the training workspace."""
import argparse
from collections import defaultdict
from decimal import Decimal
import json
from math import isclose
from pathlib import Path
import uuid
import zlib

import numpy as np
import psycopg

from study import MODELS


SCALE = 10**28
CAP = 1440
BUDGET = 7200
RECORD = np.dtype([("game", "<i8"), ("team", "<i8"), ("player", "<i8"), ("pred", "<f8")])


def seconds(value):
    numerator, denominator = Decimal(str(value)).as_integer_ratio()
    return div_round(numerator * SCALE, denominator)


def div_round(numerator, denominator):
    q, r = divmod(numerator, denominator)
    return q + (2*r > denominator or (2*r == denominator and q % 2 == 1))


def distribute(scores, player_ids):
    """Find the active set by clipping violated bounds, then round the exact shares."""
    n = len(scores)
    free = list(range(n))
    output = [0] * n
    budget = BUDGET
    while free:
        count = len(free)
        offset = sum(scores[i] for i in free) - budget * SCALE
        denominator = count * SCALE
        shares = {i: count * scores[i] - offset for i in free}
        below = {i for i, v in shares.items() if v < 0}
        above = {i for i, v in shares.items() if v > CAP * denominator}
        if below and above:
            raise ValueError("Girdiler 0–1.440 saniye dışında.")
        if not below and not above:
            fractions = []
            for i, value in shares.items():
                output[i], remainder = divmod(value, denominator)
                fractions.append((-remainder, player_ids[i], i))
            extra = BUDGET - sum(output)
            for _, _, i in sorted(fractions)[:extra]:
                output[i] += 1
            break
        for i in above:
            output[i] = CAP
        budget -= len(above) * CAP
        free = [i for i in free if i not in below and i not in above]
    if sum(output) != BUDGET or any(v < 0 or v > CAP for v in output):
        raise ValueError("Takım süre bütçesi veya oyuncu sınırı geçersiz.")
    return output


def source_rows(conn, source):
    rows = conn.execute("""
        SELECT game_id,team_id,player_id,day::text,season,player_group,actual,raw->>'b2',(allocated->>'b2')::int
        FROM ml.h2_allocation_rows WHERE report_id=%s AND reference_team ORDER BY game_id,team_id,player_id
        """, (source,)).fetchall()
    teams, by_key = defaultdict(list), {}
    for i,(game, team, player, *_rest) in enumerate(rows):
        by_key[game,team,player] = i
        teams[game,team].append(i)
    return rows, list(teams.values()), by_key


def vector(conn, report, model, variant, rows, by_key):
    result = np.empty(len(rows))
    seen = np.zeros(len(rows), dtype=bool)
    with conn.cursor(name="r12_independent_packets") as cur:
        cur.execute("""SELECT season,day::text,player_count,forecast_payload FROM ml.h2_ablation_days
                       WHERE run_id=%s AND model=%s AND variant=%s""", (report,model,variant))
        for season, day, count, payload in cur:
            packet = np.frombuffer(zlib.decompress(payload), dtype=RECORD)
            if len(packet) != count:
                raise ValueError(f"Günlük tahmin sayısı hatalı: {day}.")
            for g,t,p,value in packet.tolist():
                i = by_key[g,t,p]
                if seen[i] or rows[i][3:5] != (day,season):
                    raise ValueError(f"Tahminler farklı maça veya güne ait: {day}.")
                seen[i], result[i] = True,value
    if not seen.all():
        raise ValueError(f"Eksik tahmin arşivi: {model}/{variant}.")
    return result


def same(observed, expected, key):
    valid = observed is None and expected is None
    if observed is not None and expected is not None:
        valid = isclose(observed, expected, rel_tol=1e-9, abs_tol=1e-8)
    if not valid:
        raise ValueError(f"{key}: arşiv {observed}, bağımsız hesap {expected}.")


def average(values):
    return float(np.mean(values)) if len(values) else None


def duration_band(row, selected, before, after, games):
    raw_before, before_error, before_fallback = (a[selected] for a in before)
    raw_after, after_error, after_fallback = (a[selected] for a in after)
    expected = dict(players=int(selected.sum()), games=len(np.unique(games[selected])),
        beforeBias=average(before_error), afterBias=average(after_error),
        gain=average(np.abs(before_error)-np.abs(after_error)),
        rawGain=average(np.abs(raw_before)-np.abs(raw_after)),
        beforeFallbackPlayers=int(before_fallback.sum()), afterFallbackPlayers=int(after_fallback.sum()),
        bothLearnedPlayers=int((~before_fallback & ~after_fallback).sum()))
    for field,value in expected.items():
        same(row[field], value, field)


def compare(row, selected, before, after, games, b2_error):
    raw_before, allocated_before, fallback_before = (a[selected] for a in before)
    raw_after, allocated_after, fallback_after = (a[selected] for a in after)
    gains = np.abs(allocated_before) - np.abs(allocated_after)
    mean_gain = average(gains)
    matched_games, index = np.unique(games[selected], return_inverse=True)
    low = high = None
    if len(matched_games) >= 2:
        sums = np.bincount(index, weights=gains)
        centered = sums - np.bincount(index) * mean_gain
        std = np.sqrt(len(matched_games) * np.var(centered, ddof=1)) / len(gains)
        low, high = mean_gain - 1.95996398454 * std, mean_gain + 1.95996398454 * std
    expected = dict(players=len(gains), games=len(matched_games), gain=mean_gain, low95=low, high95=high,
        rawBeforeMae=average(np.abs(raw_before)), rawAfterMae=average(np.abs(raw_after)),
        allocatedBeforeMae=average(np.abs(allocated_before)), allocatedAfterMae=average(np.abs(allocated_after)),
        beforeRmse=float(np.sqrt(np.mean(allocated_before**2))) if len(gains) else None,
        afterRmse=float(np.sqrt(np.mean(allocated_after**2))) if len(gains) else None,
        beforeBias=average(allocated_before), afterBias=average(allocated_after),
        beforeFallbackPlayers=int(fallback_before.sum()), afterFallbackPlayers=int(fallback_after.sum()),
        gainVsB2=average(b2_error[selected] - np.abs(allocated_after)))
    for field,value in expected.items():
        same(row[field], value, field)


def verify(conn, report):
    source, spec = conn.execute("""SELECT p.source_allocation_id,r.settings FROM ml.h2_published_ablation_reports p
        JOIN ml.h2_ablation_runs r USING (id) WHERE p.id=%s""", (report,)).fetchone()
    rows, teams, by_key = source_rows(conn, source)
    games, seasons, roles = (np.asarray([r[k] for r in rows]) for k in (0,4,5))
    target = np.asarray([r[6] for r in rows], dtype=float)
    base_text = [r[7] for r in rows]
    base_raw = np.asarray(base_text, dtype=float)
    base_exact = [seconds(v) for v in base_text]
    base_allocated = np.asarray([r[8] for r in rows])
    base_error = np.abs(base_allocated-target)
    rosters = [(ii,[rows[i][2] for i in ii]) for ii in teams]
    for ii, players in rosters:
        allocation = distribute([base_exact[i] for i in ii],players)
        if not np.array_equal(base_allocated[ii],allocation):
            raise ValueError("Bağımsız dağıtım R11 referansıyla eşleşmedi.")
    slices = conn.execute("""SELECT season,player_group,metrics FROM ml.h2_ablation_slices
                             WHERE report_id=%s""", (report,)).fetchall()
    matched, checks, band_checks = None, 0, 0
    bands = np.minimum(base_allocated//120, 11)
    for model in MODELS:
        forecasts = {}
        complete = np.ones(len(rows), dtype=bool)
        for variant in spec["featureColumns"]:
            learned = vector(conn, report, model, variant, rows, by_key)
            missing = np.isnan(learned)
            complete &= ~missing
            amounts = [old if absent else seconds(v) for absent,old,v in zip(missing,base_exact,learned,strict=True)]
            allocated = np.empty(len(rows), dtype=np.int16)
            for ii, players in rosters:
                allocated[ii] = distribute([amounts[i] for i in ii],players)
            forecasts[variant] = (np.where(missing,base_raw,learned) - target, allocated - target, missing)
        common = np.zeros(len(rows), dtype=bool)
        for ii,_ in rosters:
            common[ii] = complete[ii].all()
        if matched is not None and not np.array_equal(matched,common):
            raise ValueError("Dört modelin öğrenilmiş tahmin evreni farklı.")
        matched = common
        for year, role, metrics in slices:
            mask = (seasons == year if year else np.ones_like(common)) & (roles == role if role != "all" else True)
            for row in metrics["rows"] + metrics["components"]:
                if row["model"] != model:
                    continue
                before, after = forecasts[row["beforeVariant"]], forecasts[row["afterVariant"]]
                for field, chosen in (("common",mask & common),("operational",mask)):
                    compare(row[field],chosen,before,after,games,base_error)
                    checks += 1
                if year == 0 and role == "all" and "mode" in row:
                    expected_bands = [b for b in row["breakdowns"] if b["kind"] == "expected"]
                    if {b["id"] for b in expected_bands} != {str(n) for n in range(12)}:
                        raise ValueError("Beklenen süre dilimleri eksik.")
                    for b in expected_bands:
                        band = bands == int(b["id"])
                        duration_band(b, band & common, before, after, games)
                        duration_band(b["operational"], band, before, after, games)
                        band_checks += 2
        print(f"{model}: arşiv ve iki evren doğrulandı.",flush=True)
    if len(slices) != 25 or checks != len(slices) * (8*2+11) * len(MODELS) * 2:
        raise ValueError("Eksik sezon, rol, grup veya model karşılaştırması.")
    return dict(reportId=str(report), sourceAllocationId=str(source), eligiblePlayerGames=len(rows),
        commonPlayerGames=int(matched.sum()), teamGames=len(teams), models=list(MODELS),
        variantsPerModel=len(spec["featureColumns"]), checkedTeamAllocations=len(teams)*(1+len(forecasts)*len(MODELS)),
        seasonRoleSlices=len(slices), checkedPairedPopulations=checks, checkedPooledDurationBands=band_checks)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--report", required=True, type=uuid.UUID)
    parser.add_argument("--proof", type=Path)
    args = parser.parse_args()
    with psycopg.connect() as connection:
        connection.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY")
        result = verify(connection,args.report)
    if args.proof:
        args.proof.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")
    print(result)

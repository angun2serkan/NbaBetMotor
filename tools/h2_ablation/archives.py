"""Join immutable R11 targets to the R12 source, then verify each stored dated forecast's identity and coverage."""
from hashlib import sha256
import json
import zlib

import numpy as np
import pandas as pd

from metrics import common_rows
from h2_allocation.reference import input_score
from study import VARIANTS, YEARS

KEYS = ["gameId", "teamSeasonId", "playerId"]
RECORD = np.dtype([("game", "<i8"), ("team", "<i8"), ("player", "<i8"), ("prediction", "<f8")])
COLUMNS = ["gameDate", *KEYS, "group", "seasonEndYear", "margin", "h1Seconds", "h1Fouls",
           "aheadAbsent", "isTransfer", "teamAppearances", "priorQ4Games", "fullAvailable"]


def require(ok, message):
    if not ok:
        raise ValueError(message)


def inputs_for_year(directory, year, sources, features, minimum):
    pkl = directory / "inputs" / f"{year}.pkl"
    note = json.loads(pkl.with_suffix(".json").read_text())
    require(note["identity"]["sources"] == sources and note["identity"]["year"] == year, "R12 girdi kimliği farklı.")
    require(sha256(pkl.read_bytes()).hexdigest() == note["sha256"], "R12 girdi özeti farklı.")
    features_all = pd.read_pickle(pkl)
    complete = features_all[list(features["full"])].notna().all(axis=1)
    require(np.array_equal(complete, features_all.fullAvailable), "Tam model girdi kapsamı uyuşmuyor.")
    require(features_all.gameDate.is_monotonic_increasing and features_all.seasonEndYear.eq(year).all(),
            "R12 girdi tarihleri sırasız veya sezon yanlış.")
    valid = complete & features_all.actualH2Seconds.notna()
    daily = valid.groupby(features_all.gameDate).sum()
    before = daily.cumsum().shift(fill_value=0)
    scored = features_all.loc[features_all.isScored]
    frame = scored[COLUMNS].copy()
    frame["trainingCount"] = frame.gameDate.map(before).astype(int)
    frame["inputActual"] = scored.actualH2Seconds
    trainable = frame.trainingCount.to_numpy() >= minimum
    for variant in VARIANTS:
        frame["ok_" + variant] = trainable & scored[list(features[variant])].notna().all(axis=1).to_numpy()
    return frame, note["sha256"]


def load_source(conn, directory, allocation, features, minimum):
    source, scope = conn.execute("""SELECT document->'sources',document->'scope' FROM ml.h2_allocation_reports
                                    WHERE id=%s AND document IS NOT NULL""", (allocation,)).fetchone()
    frames, hashes = [], {}
    for year in YEARS:
        frame, hashes[str(year)] = inputs_for_year(directory, year, source, features, minimum)
        frames.append(frame)
    frame = pd.concat(frames, ignore_index=True)
    source_rows = conn.execute("""
        SELECT game_id,team_id,player_id,season,day::text,player_group,h1,actual,reference_team,
               raw->>'b2',(allocated->>'b2')::int
        FROM ml.h2_allocation_rows WHERE report_id=%s""", (allocation,)).fetchall()
    r11 = pd.DataFrame(source_rows, columns=KEYS+["refSeason", "refDate", "refGroup", "refH1", "actual",
                                                  "refTeam", "b2Text", "b2Allocated"])
    merged = frame.merge(r11, on=KEYS, how="left", sort=False, validate="one_to_one")
    require(len(frame) == len(r11) == scope["eligiblePlayerGames"] and merged.refTeam.eq(True).all(),
            "R11 kapsamı R12 kadrolarıyla uyuşmuyor veya bir aday takımda B2 eksik.")
    require(merged.group.eq(merged.refGroup).all() and merged.seasonEndYear.eq(merged.refSeason).all()
            and merged.gameDate.eq(merged.refDate).all() and np.array_equal(merged.refH1, merged.h1Seconds, equal_nan=True)
            and np.array_equal(merged.inputActual, merged.actual, equal_nan=True), "R11/R12 oyuncu-maç verileri farklı.")
    require(merged.actual.between(0,1440).all(), "R11 ölçüm hedefi eksik veya geçersiz.")
    merged["b2Exact"] = merged.b2Text.map(input_score)
    merged["b2Raw"] = merged.b2Text.astype(float)
    merged["teamIndex"] = merged.groupby(["gameId","teamSeasonId"], sort=False).ngroup()
    teams = list(merged.groupby("teamIndex", sort=True).indices.values())
    require((merged.groupby("teamIndex").b2Allocated.sum() == 7200).all(), "R11 B2 takım bütçesi değişti.")
    common = common_rows(merged, ~merged.ok_full.to_numpy())
    return merged, teams, common, source, hashes


def day_grid(frame):
    return {day: np.asarray(indices) for day, indices in frame.groupby("gameDate", sort=False).indices.items()}


def read_variant(conn, report, model, variant, frame, grid):
    result = np.full(len(frame), np.nan)
    seen = set()
    coverage = frame["ok_"+variant].to_numpy()
    keys = frame[KEYS].to_numpy()
    prior = frame.trainingCount.to_numpy()
    seasons = frame.seasonEndYear.to_numpy()
    digest = sha256()
    with conn.cursor(name="r12_forecast_stream") as cursor:
        cursor.itersize = 128
        cursor.execute("""SELECT season,day::text,training_count,player_count,forecast_payload
                           FROM ml.h2_ablation_days WHERE run_id=%s AND model=%s AND variant=%s ORDER BY season,day""",
                       (report, model, variant))
        for season, day, train, count, payload in cursor:
            require(day not in seen and day in grid, "Tekrarlanan veya beklenmeyen tahmin günü.")
            seen.add(day)
            i = grid[day]
            require(len(i) == count and np.all(seasons[i] == season) and np.all(prior[i] == train),
                    f"Günlük eğitim geçmişi veya kadro sayısı farklı: {season}/{day}.")
            raw = zlib.decompress(payload)
            values = np.frombuffer(raw, dtype=RECORD)
            require(len(values) == count, "Arşivlenmiş günün satır sayısı farklı.")
            # Keys and null positions are checked on the actual stored forecast, not reconstructed predictions.
            for col, k in enumerate(("game", "team", "player")):
                require(np.array_equal(values[k], keys[i, col]), f"R12 arşivinde oyuncu sırası değişti: {day}.")
            p = values["prediction"]
            finite = np.isfinite(p)
            require(np.array_equal(finite, coverage[i]) and not np.isinf(p).any()
                    and np.all((p[finite] >= 0) & (p[finite] <= 1440)), f"R12 tahmin kapsamı farklı: {day}/{variant}.")
            result[i] = p
            digest.update(day.encode())
            digest.update(raw)
    require(seen == grid.keys(), f"R12 günleri eksik: {model}/{variant}.")
    return result, digest.hexdigest()

"""Audit a finished comparison against its immutable archives and persisted reports.

Run with the same Python environment as worker.py and a read-only PG connection.
The JSON output includes coverage, parity and filtered metric verification counts.
"""
import argparse
from collections import defaultdict
from hashlib import sha256
import json
import math
from pathlib import Path
from uuid import UUID

import numpy as np
import pandas as pd
import psycopg

from features import VARIANTS, load_season


MODELS = ("ridge", "random_forest", "catboost", "ebm")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def close(value, expected):
    if expected is None:
        require(value is None, f"Beklenen boş ölçü: {value}")
    else:
        require(value is not None and math.isclose(value, expected, abs_tol=2e-6, rel_tol=1e-9),
                f"Rapor ölçüsü uyuşmadı: {value} / {expected}")


def check_cell(metrics, variant, base, step_common, selected, data, summary):
    targets = data.actualH2Seconds.to_numpy(dtype=float)
    games = data.gameId.to_numpy()
    common = selected & np.isfinite(targets) & step_common
    n = int(common.sum())
    game_count = len(set(games[common]))
    require(metrics["common"] == n and metrics["eligible"] == int(selected.sum()) and metrics["games"] == game_count,
            "Ortak oyuncu-maç kapsamı veya maç sayısı uyuşmuyor.")
    for idx, m in enumerate(MODELS):
        outcome = targets[common]
        errors = variant[common, idx] - outcome
        abs_err = np.abs(errors)
        prior = np.abs(base[common, idx] - outcome)
        measure = next(x for x in metrics["models"] if x["model"] == m)
        require(measure["coverage"] == np.count_nonzero(selected & np.isfinite(targets) & np.isfinite(variant[:, idx])),
                "Model kapsamı uyuşmuyor.")
        close(measure["maeSeconds"], abs_err.mean() if n else None)
        close(measure["biasSeconds"], errors.mean() if n else None)
        close(measure["rmseSeconds"], np.sqrt(np.mean(errors**2)) if n else None)
        close(measure["baseMaeSeconds"], prior.mean() if n else None)
        require(measure["under"] == np.sum(errors < -1e-8) and measure["over"] == np.sum(errors > 1e-8),
                "Hata yönü uyuşmuyor.")
        delta = prior - abs_err
        gain = np.mean(delta) if n else None
        close(measure["gainSeconds"], gain)
        if game_count > 1:
            totals = pd.Series(delta - gain).groupby(games[common]).sum().to_numpy()
            radius = 1.95996398454 * np.sqrt(np.sum(totals**2) * game_count / (game_count-1)) / n
            close(measure["low95Seconds"], gain - radius)
            close(measure["high95Seconds"], gain + radius)
        for ref, column in (("R04", "r04Seconds"), ("R05", "r05Seconds")):
            source = data[column].to_numpy(dtype=float)
            mask = common & np.isfinite(source)
            row = next(x for x in metrics["references"] if x["name"] == ref and x["model"] == m)
            close(row["count"], int(mask.sum()))
            close(row["maeSeconds"], np.mean(np.abs(source[mask]-targets[mask])) if mask.any() else None)
            close(row["modelMaeSeconds"], np.mean(np.abs(variant[mask, idx]-targets[mask])) if mask.any() else None)
        summary["verifiedModelCells"] += 1


def availability(frame, step):
    """Expected forecast availability from that season's prior complete training rows."""
    variants = VARIANTS[step]
    columns = list(dict.fromkeys(f for subset in variants.values() for f in subset))
    complete = np.isfinite(frame[columns].to_numpy(dtype=float)).all(axis=1)
    eligible = complete & frame.actualH2Seconds.notna().to_numpy()
    counts = pd.Series(eligible, index=frame.gameDate).groupby(level=0).sum().sort_index()
    history = counts.cumsum().shift(1, fill_value=0).to_dict()
    trained = frame.gameDate.map(history).to_numpy() >= 30
    projected = frame[["seasonEndYear", "gameId", "playerId"]].copy()
    for name, selected in variants.items():
        present = np.isfinite(frame[list(selected)].to_numpy(dtype=float)).all(axis=1)
        if step == "R08" and name in ("shooting", "handling", "rebounds", "defense"):
            present = complete
        projected[name] = trained & present
    return projected[frame.isScored]


def verify_targets(conn, source_id, frames):
    game_targets = {(r.gameId, r.playerId): r.actualH2Seconds
                    for frame in frames for r in frame[["gameId", "playerId", "actualH2Seconds"]].itertuples()}
    snapshot_id, = conn.execute("""
        SELECT (report_json::jsonb->>'snapshotRunId')::uuid FROM ml.h2_performance_runs WHERE id=%s
    """, (source_id,)).fetchone()
    packets = conn.execute("""
        SELECT g.game_id,g.target_hash,t.payload FROM ml.h2_snapshot_games g
        JOIN ml.h2_snapshot_targets t ON t.hash=g.target_hash
        WHERE g.run_id=%s AND g.exclusion_reason IS NULL
    """, (snapshot_id,))
    games = 0
    for game_id, expected_hash, target_text in packets:
        require(sha256(target_text.encode()).hexdigest() == expected_hash, "R03 hedef özeti uyuşmuyor.")
        for row in json.loads(target_text):
            expected = game_targets.pop((game_id, row["playerId"]))
            q3, q4 = row["q3Seconds"], row["q4Seconds"]
            actual = q3 + q4 if q3 is not None and q4 is not None else None
            require(row["h2Seconds"] == actual and ((pd.isna(expected) and actual is None) or actual == expected),
                    "R03 çeyrek hedefi karşılaştırma girdisiyle uyuşmuyor.")
        games += 1
    require(not game_targets, "Kaynakta maç etiketleri eksik.")
    return games


def verify(conn, run_id):
    status, source, settings = conn.execute(
        "SELECT status,source_run_id,settings FROM ml.h2_comparison_runs WHERE id=%s", (run_id,)).fetchone()
    require(status == "completed", "Yayımlanmış bir karşılaştırma gerekir.")
    frames = [load_season(conn, y, source) for y in (2023, 2024, 2025, 2026)]
    source_games = verify_targets(conn, source, frames)
    snapshots = pd.concat(frames, ignore_index=True)
    data = snapshots[snapshots.isScored].sort_values(["seasonEndYear", "gameId", "playerId"]).reset_index(drop=True)
    expected_keys = data[["gameId", "playerId"]].to_numpy()
    requires_parity = settings["parameters"]["ridge"].get("alpha") == 1
    require(not data.duplicated(["gameId", "playerId"]).any(), "Girdi arşivinde tekrarlanan oyuncu-maç var.")
    manifest = conn.execute("SELECT step,model,variant FROM ml.h2_comparison_reports WHERE run_id=%s", (run_id,)).fetchall()
    required_reports = {(s, m, v) for s in VARIANTS for m in MODELS for v in VARIANTS[s]} | {(None, None, None)}
    require(set(manifest) == required_reports and len(manifest) == len(required_reports), "Reports yayın dizini eksik.")
    counts = dict(verifiedSourceTargetPackets=source_games, verifiedForecastRows=0, verifiedEstimateSlots=0, verifiedRidgeVariants=0,
                  verifiedMetricCells=0, verifiedModelCells=0, maxRidgeDifferenceSeconds=0.)
    seasons = data.seasonEndYear.to_numpy()
    groups = data.group.to_numpy()
    margin = data.margin.to_numpy(dtype=float)
    filters = [(0, "all", "all", "all", np.ones(len(data), bool))]
    filters.extend((y, "all", "all", "all", seasons == y) for y in (2023, 2024, 2025, 2026))
    filters.extend([(0, "starter", "1-5", "leading", (groups == "starter") & (margin >= 1) & (margin <= 5)),
                    (0, "bench_zero", "21+", "trailing", (groups == "bench_zero") & (margin <= -21)),
                    (2024, "bench_played", "0", "tied", (groups == "bench_played") & (margin == 0) & (seasons == 2024))])
    outcomes = defaultdict(dict)
    arch_hashes = {}
    for step, variants in VARIANTS.items():
        expected_availability = pd.concat([availability(f, step) for f in frames]).sort_values(
            ["seasonEndYear", "gameId", "playerId"])[list(variants)].to_numpy(dtype=bool)
        all_predictions = np.full((len(data), len(variants), len(MODELS)), np.nan)
        for m_idx, model in enumerate(MODELS):
            records = conn.execute("""
                SELECT game_id,player_id,season,day,team_id,player_group,margin,h1,actual,ref04,ref05,predictions
                FROM ml.h2_comparison_rows WHERE run_id=%s AND step=%s AND model=%s
                ORDER BY season,game_id,player_id
            """, (run_id, step, model)).fetchall()
            require(len(records) == len(data) and np.array_equal(expected_keys, [r[:2] for r in records]),
                    "Tahmin arşivinde eksik veya tekrarlanan oyuncu-maç var.")
            for pos, column in ((2, "seasonEndYear"), (4, "teamSeasonId"), (6, "margin"), (7, "h1Seconds"),
                                (8, "actualH2Seconds"), (9, "r04Seconds"), (10, "r05Seconds")):
                a, b = np.array([r[pos] for r in records], dtype=float), data[column].to_numpy(dtype=float)
                require(np.array_equal(a, b, equal_nan=True), f"Arşiv yönlendirmesi veya hedef hatalı: {column}")
            require(np.array_equal([r[3].isoformat() for r in records], data.gameDate)
                    and np.array_equal([r[5] for r in records], groups), "Tarih veya oyuncu grubu uyuşmuyor.")
            require(all(r[-1].keys() == variants.keys() for r in records), "Tahmin alanları uyuşmuyor.")
            preds = np.array([[r[-1][v] for v in variants] for r in records], dtype=float)
            require(np.all(np.isnan(preds) | ((preds >= 0) & (preds <= 1440))), "H2 tahmin sınırı aşıldı.")
            require(np.array_equal(np.isfinite(preds), expected_availability),
                    f"{step}/{model}: önceki eğitim satırları veya girdi kapsamına göre beklenmeyen tahmin.")
            all_predictions[:, :, m_idx] = preds
            arch_hashes[f"{step}/{model}"] = sha256(preds.astype("<f8", copy=False).tobytes()).hexdigest()
            counts["verifiedForecastRows"] += len(records)
            counts["verifiedEstimateSlots"] += preds.size
            if requires_parity and step in ("R06", "R07", "R08") and model == "ridge":
                for i, variant in enumerate(variants):
                    original = data[f"archived_{step}_{variant}"].to_numpy(dtype=float)
                    require(np.allclose(preds[:, i], original, atol=2e-6, rtol=1e-9, equal_nan=True),
                            f"Arşivlenmiş Ridge tahmini farklı: {step}/{variant}")
                    counts["verifiedRidgeVariants"] += 1
                    counts["maxRidgeDifferenceSeconds"] = max(counts["maxRidgeDifferenceSeconds"],
                                                               float(np.nanmax(np.abs(preds[:, i] - original))))
            del records
        step_common = np.isfinite(all_predictions).all(axis=(1, 2))
        for i, variant in enumerate(variants):
            for year, group, band, side, selection in filters:
                if not selection.any():
                    continue
                cell = conn.execute("""
                    SELECT metrics FROM ml.h2_comparison_cells WHERE run_id=%s AND step=%s AND variant=%s AND
                    season=%s AND player_group=%s AND band=%s AND side=%s
                """, (run_id, step, variant, year, group, band, side)).fetchone()
                require(cell is not None, "Filtrelenmiş sonuç kaydı bulunamadı.")
                body, = cell
                check_cell(body, all_predictions[:, i, :], all_predictions[:, 0, :], step_common, selection, data, counts)
                counts["verifiedMetricCells"] += 1
                if year == 0 and group == "all":
                    outcomes[step][variant] = {"common": body["common"],
                        "models": {r["model"]: {key: r[key] for key in ("maeSeconds", "gainSeconds", "low95Seconds", "high95Seconds")}
                                   for r in body["models"]}}
    completed_days, = conn.execute("SELECT count(*) FROM ml.h2_comparison_days WHERE run_id=%s", (run_id,)).fetchone()
    require(completed_days == data.gameDate.nunique() * len(VARIANTS) * len(MODELS), "Günlük kontrol noktası eksik.")
    return {"runId": str(run_id), "sourceRunId": str(source), "reportCount": len(manifest), "games": data.gameId.nunique(),
            "playerGames": len(data), "seasonDays": data.gameDate.nunique(), "completedDayTasks": completed_days,
            "trainingCodeHash": settings["trainingCodeHash"], "parameters": settings["parameters"],
            "verification": counts, "forecastSha256ByStepAndModel": arch_hashes, "overall": outcomes}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run-id", type=UUID, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    with psycopg.connect("", autocommit=True) as connection:
        result = verify(connection, args.run_id)
    args.output.write_text(json.dumps(result, indent=2, ensure_ascii=False) + "\n")

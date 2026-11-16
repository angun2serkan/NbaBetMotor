"""Run/resume a queued four-season experiment against the PostgreSQL database in PG*."""
import argparse
import concurrent.futures
import datetime as dt
import functools
import hashlib
import importlib.metadata
import json
import multiprocessing
import os
from pathlib import Path
import signal
import tempfile
import time
import uuid

# Parallelism is across independently trained studies, not within estimators.
for variable in ("OPENBLAS_NUM_THREADS", "OMP_NUM_THREADS", "MKL_NUM_THREADS", "VECLIB_MAXIMUM_THREADS"):
    os.environ[variable] = "1"

import numpy as np
import pandas as pd
import psycopg
from psycopg.types.json import Jsonb

from features import VARIANTS, load_season
from models import SEED, MIN_TRAINING_ROWS, DEFAULT_PARAMETERS, FIXED_SETTINGS, resolve_parameters, predict
from reporting import publish_metrics

SEASONS = (2023, 2024, 2025, 2026)
PACKAGES = ("numpy", "pandas", "scipy", "scikit-learn", "catboost", "interpret-core", "psycopg", "Brotli")
STEP_TITLES = {
    "R04": "İlk yarı süresi", "R05": "Trend, kadro ve transfer", "R06": "H1 sapması ve çeyrekler",
    "R07": "Faul yükü", "R08": "İlk yarı performansı",
}
MODEL_TITLES = {"ridge": "Ridge", "random_forest": "Random Forest", "catboost": "CatBoost", "ebm": "EBM"}
VARIANT_TITLES = {
    "history": "Geçmiş ve rol", "h1": "Güncel H1", "base": "Temel", "trend": "Süre trendi",
    "context": "Kadro koşulu", "transfer": "Transfer ve takım geçmişi", "deviation": "Kişisel sapma",
    "quarters": "Çeyrek dağılımı", "linear": "Toplam faul", "categories": "Faul düzeyleri",
    "raw": "Ham H1", "combined": "Ham H1 ve sapma", "shooting": "Şut", "rebounds": "Ribaund",
    "handling": "Asist ve top kaybı", "defense": "Top çalma ve blok",
}


def connection():
    return psycopg.connect("", autocommit=True)


def versions():
    return {p: importlib.metadata.version(p) for p in PACKAGES}


def settings(requested, source_id):
    params = resolve_parameters(requested.get("parameters", {}))
    version = hashlib.sha256()
    for name in ("features.py", "models.py", "worker.py"):
        version.update(Path(__file__).with_name(name).read_bytes())
    return {
        "sourceRunId": str(source_id), "parameters": params, "fixedParameters": FIXED_SETTINGS,
        "variantSets": {s: list(v) for s, v in VARIANTS.items()}, "featureColumns": VARIANTS,
        "versions": versions(), "trainingCodeHash": version.hexdigest(), "seed": SEED,
        "minimumTrainingRows": MIN_TRAINING_ROWS, "seasonEndYears": list(SEASONS),
        "firstScoredDate": "2023-01-01", "trainingCutoff": "within-season previous game days",
        "target": "Q3 + Q4 seconds", "forecastRangeSeconds": [0, 1440],
    }


class Cancelled(Exception):
    pass


@functools.lru_cache(maxsize=1)
def read_inputs(path):
    # This path is always produced by the parent in its own private temporary directory.
    return pd.read_pickle(path)


def score_day(step, model, parameters, train_x, train_y, test_x, columns):
    names = list(columns)
    estimates = np.full((len(test_x), len(names)), np.nan)
    if len(train_y) < MIN_TRAINING_ROWS:
        return estimates
    complete_today = np.isfinite(test_x).all(axis=1)
    for i, (variant, indices) in enumerate(columns.items()):
        x = test_x[:, indices]
        available = np.isfinite(x).all(axis=1)
        if step == "R08" and variant in ("shooting", "handling", "rebounds", "defense"):
            available = complete_today
        if available.any():
            estimates[available, i] = predict(model, parameters, train_x[:, indices], train_y, x[available])
    return estimates


def verify_ridge(step, model, parameters, day_rows, estimates):
    if model != "ridge" or parameters != DEFAULT_PARAMETERS["ridge"] or step not in ("R06", "R07", "R08"):
        return
    for col, variant in enumerate(VARIANTS[step]):
        expected = day_rows[f"archived_{step}_{variant}"].to_numpy(dtype=float)
        if not np.allclose(expected, estimates[:, col], atol=2e-6, rtol=1e-9, equal_nan=True):
            bad = np.where(~np.isclose(expected, estimates[:, col], atol=2e-6, rtol=1e-9, equal_nan=True))[0][0]
            row = day_rows.iloc[bad]
            raise ValueError(f"{step}/{variant} Ridge arşiviyle uyuşmuyor: maç {row.gameId}, "
                             f"oyuncu {row.playerId}, beklenen {expected[bad]}, tahmin {estimates[bad,col]}.")


def number_or_none(x, cast):
    return None if pd.isna(x) else cast(x)


def archive_day(conn, key, frame, estimates, variants):
    run_id, step, model, year, day = key
    meta = frame[["gameId", "teamSeasonId", "playerId", "playerName", "group", "margin", "h1Seconds",
                  "r04Seconds", "r05Seconds"]].itertuples(index=False, name=None)
    with conn.transaction(), conn.cursor() as cur, cur.copy("""
        COPY ml.h2_comparison_rows(run_id,step,model,season,day,game_id,team_id,player_id,player_name,
             player_group,margin,h1,ref04,ref05,predictions) FROM STDIN
    """) as copy:
        for (game, team, player, name, group, margin, h1, r04, r05), values in zip(meta, estimates, strict=True):
            payload = {k: None if not np.isfinite(v) else float(v) for k, v in zip(variants, values, strict=True)}
            copy.write_row((run_id, step, model, year, day, int(game), int(team), int(player),
                            number_or_none(name, str), group, number_or_none(margin, int), number_or_none(h1, int),
                            number_or_none(r04, float), number_or_none(r05, float), Jsonb(payload)))


def score_archive(conn, key, day_rows, elapsed_ms):
    # The preceding transaction durably saved predictions before attaching any outcome.
    with conn.transaction():
        result = conn.execute("""
            UPDATE ml.h2_comparison_rows r SET actual=t.h2
            FROM unnest(%s::bigint[],%s::bigint[],%s::int[]) t(g,p,h2)
            WHERE (r.run_id,r.step,r.model,r.season,r.day)=(%s,%s,%s,%s,%s)
              AND r.game_id=t.g AND r.player_id=t.p
        """, (day_rows.gameId.tolist(), day_rows.playerId.tolist(),
              [number_or_none(y, int) for y in day_rows.actualH2Seconds], *key))
        if result.rowcount != len(day_rows):
            raise ValueError("Gün arşivi aday kadroyla uyuşmuyor.")
        conn.execute("INSERT INTO ml.h2_comparison_days(run_id,step,model,season,day,training_ms) "
                     "VALUES(%s,%s,%s,%s,%s,%s)", (*key, elapsed_ms))


def run_cell(run_id, path, step, model, year, options):
    variants = VARIANTS[step]
    union = list(dict.fromkeys(col for values in variants.values() for col in values))
    names = {v: [union.index(c) for c in cols] for v, cols in variants.items()}
    frame = read_inputs(path)
    days = frame.gameDate.to_numpy(dtype=str)
    if np.any(days[1:] < days[:-1]):
        raise ValueError("Sezon girdileri tarih sırasıyla yüklenmeli.")
    full_x = frame[union].to_numpy(dtype=float)
    y = frame.actualH2Seconds.to_numpy(dtype=float)
    train = np.isfinite(full_x).all(axis=1) & np.isfinite(y)
    scored = frame.isScored.to_numpy(dtype=bool)
    past_days = days[train]
    past_x, past_y = full_x[train], y[train]
    scope = (run_id, step, model, year)
    with connection() as conn:
        # Keeps orphaned workers from racing identical work after parent restart.
        conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))", ("/".join(map(str, scope)),))
        checkpoints = {str(r[0]) for r in conn.execute(
            "SELECT day FROM ml.h2_comparison_days WHERE (run_id,step,model,season)=(%s,%s,%s,%s)", scope)}
        archived = {str(r[0]) for r in conn.execute(
            "SELECT DISTINCT day FROM ml.h2_comparison_rows WHERE (run_id,step,model,season)=(%s,%s,%s,%s)", scope)}
        for date in np.unique(days[scored]):
            if str(date) in checkpoints:
                continue
            state = conn.execute("SELECT status FROM ml.h2_comparison_runs WHERE id=%s", (run_id,)).fetchone()
            if state != ("running",):
                raise Cancelled()
            start = time.monotonic()
            key = (*scope, dt.date.fromisoformat(str(date)))
            today = np.where((days == date) & scored)[0]
            current = frame.iloc[today]
            if str(date) not in archived:
                cutoff = past_days.searchsorted(date, side="left")
                estimates = score_day(step, model, options, past_x[:cutoff], past_y[:cutoff], full_x[today], names)
                verify_ridge(step, model, options, current, estimates)
                archive_day(conn, key, current, estimates, variants)
            score_archive(conn, key, current, round((time.monotonic() - start) * 1000))
    return (year, step, model)


def publish(conn, run_id, variant_sets):
    publish_metrics(conn, run_id, variant_sets)
    with conn.transaction():
        run = conn.execute("SELECT status,title FROM ml.h2_comparison_runs WHERE id=%s FOR UPDATE", (run_id,)).fetchone()
        if run[0] != "running":
            raise Cancelled()
        records = [(run_id, run_id, None, None, None, run[1])]
        for step, variants in variant_sets.items():
            for model in DEFAULT_PARAMETERS:
                for variant in variants:
                    report_id = uuid.uuid5(run_id, f"{step}/{model}/{variant}")
                    title = f"{step} · {STEP_TITLES[step]} · {MODEL_TITLES[model]} · {VARIANT_TITLES[variant]}"
                    records.append((report_id, run_id, step, model, variant, title))
        with conn.cursor() as cur:
            cur.executemany("INSERT INTO ml.h2_comparison_reports(id,run_id,step,model,variant,title) "
                            "VALUES(%s,%s,%s,%s,%s,%s) ON CONFLICT (id) DO NOTHING", records)
        conn.execute("UPDATE ml.h2_comparison_runs SET status='completed',completed_at=now(),error=NULL WHERE id=%s",
                     (run_id,))


def run(conn, run_id, workers):
    if not conn.execute("SELECT pg_try_advisory_lock(hashtextextended(%s,0))", (str(run_id),)).fetchone()[0]:
        return
    run = conn.execute("SELECT status,source_run_id,requested_settings,settings FROM ml.h2_comparison_runs WHERE id=%s",
                       (run_id,)).fetchone()
    if not run:
        raise ValueError("Karşılaştırma koşusu bulunamadı.")
    if run[0] not in ("running", "queued"):
        return
    try:
        manifest = settings(run[2], run[1])
        if run[3] and run[3] != json.loads(json.dumps(manifest)):
            raise ValueError("Kaydedilen deneyin ayarları veya yazılım sürümü değişti. Yeni koşu başlatın.")
        claimed = conn.execute("UPDATE ml.h2_comparison_runs SET status='running',error=NULL,settings=%s WHERE id=%s "
                               "AND status IN ('queued','running')", (Jsonb(manifest), run_id))
        if not claimed.rowcount:
            raise Cancelled()
        with tempfile.TemporaryDirectory(prefix="h2-comparison-") as tmp, concurrent.futures.ProcessPoolExecutor(
                max_workers=workers, mp_context=multiprocessing.get_context("spawn")) as pool:
            futures = []
            try:
                for year in SEASONS:
                    frame = load_season(conn, year, run[1])
                    path = Path(tmp) / f"{year}.pkl"
                    frame.to_pickle(path)
                    print(f"{year}: {len(frame)} aday/geçmiş satırı hazır.", flush=True)
                    for step in VARIANTS:
                        for model, params in manifest["parameters"].items():
                            futures.append(pool.submit(run_cell, run_id, path, step, model, year, params))
                    del frame
                for future in concurrent.futures.as_completed(futures):
                    print("Tamamlandı", *future.result(), flush=True)
            except BaseException as err:
                for future in futures:
                    future.cancel()
                if not isinstance(err, (KeyboardInterrupt, Cancelled)):
                    fail(conn, run_id, err)
                pool.terminate_workers() if hasattr(pool, "terminate_workers") else None
                raise
        publish(conn, run_id, manifest["variantSets"])
        print(f"Reports yayını tamamlandı: {run_id}", flush=True)
    except Cancelled:
        return
    except Exception as err:
        fail(conn, run_id, err)
        raise


def fail(conn, run_id, error):
    conn.execute("UPDATE ml.h2_comparison_runs SET status='failed',completed_at=now(),error=%s WHERE id=%s "
                 "AND status IN ('running','queued')", (str(error)[:2000], run_id))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--run-id", required=True, type=uuid.UUID)
    parser.add_argument("--workers", type=int, default=min(6, os.cpu_count() or 1))
    args = parser.parse_args()
    if args.workers < 1 or args.workers > 32:
        parser.error("--workers must be between 1 and 32")
    with connection() as database:
        run(database, args.run_id, args.workers)

"""Run the dedicated R09 experiment using the frozen R04–08 daily training/archival protocol."""
import argparse
import concurrent.futures
import hashlib
import json
import multiprocessing
import os
from pathlib import Path
import tempfile
import uuid

import worker
from psycopg.types.json import Jsonb
from r09_features import Q4_WINDOW, VARIANTS, load_r09


def register_study():
    # Registration is local to this dedicated process and its spawned training workers.
    worker.VARIANTS["R09"] = VARIANTS
    worker.STEP_TITLES["R09"] = "Devre farkı, rol ve geçmiş Q4 kullanımı"
    worker.VARIANT_TITLES.update(base="R08 ham H1 temeli", margin="Devre farkı",
                                 role_margin="Devre farkı × rol", q4="Geçmiş Q4 kullanımı")


def settings(requested, source_id):
    if requested.get("scope") != "R09":
        raise ValueError("R09 koşu kapsamı gerekiyor.")
    manifest = worker.settings(requested, source_id)
    files = ("features.py", "models.py", "worker.py", "r09_features.py", "r09_worker.py")
    digest = hashlib.sha256()
    for name in files:
        digest.update(Path(__file__).with_name(name).read_bytes())
    manifest.update(scope="R09", trainingCodeHash=digest.hexdigest(), variantSets={"R09": list(VARIANTS)},
                    featureColumns={"R09": VARIANTS}, q4Window=Q4_WINDOW,
                    q4History="prior roster appearances within same season and team stint; valid zeros included",
                    roleReference="bench_played", longH2Seconds=1080, underPredictionSeconds=180)
    return manifest


def run(conn, run_id, workers):
    if not conn.execute("SELECT pg_try_advisory_lock(hashtextextended(%s,0))", (str(run_id),)).fetchone()[0]:
        return
    record = conn.execute("SELECT status,source_run_id,requested_settings,settings FROM ml.h2_comparison_runs WHERE id=%s",
                          (run_id,)).fetchone()
    if not record:
        raise ValueError("R09 koşusu bulunamadı.")
    if record[0] not in ("queued", "running"):
        return
    try:
        manifest = settings(record[2], record[1])
        if record[3] and record[3] != json.loads(json.dumps(manifest)):
            raise ValueError("Koşuda kullanılan yazılım veya ayar sürümü değişti. Yeni koşu başlatın.")
        if not conn.execute("UPDATE ml.h2_comparison_runs SET status='running',error=NULL,settings=%s WHERE id=%s "
                            "AND status IN ('queued','running')", (Jsonb(manifest), run_id)).rowcount:
            return
        register_study()
        with tempfile.TemporaryDirectory(prefix="h2-r09-") as tmp, concurrent.futures.ProcessPoolExecutor(
                max_workers=workers, mp_context=multiprocessing.get_context("spawn"), initializer=register_study) as pool:
            futures = []
            try:
                for year in worker.SEASONS:
                    frame = load_r09(conn, year, record[1])
                    path = Path(tmp) / f"{year}.pkl"
                    frame.to_pickle(path)
                    print(f"{year}: {len(frame)} R09 aday/geçmiş satırı hazır.", flush=True)
                    for model, params in manifest["parameters"].items():
                        futures.append(pool.submit(worker.run_cell, run_id, path, "R09", model, year, params))
                    del frame
                for future in concurrent.futures.as_completed(futures):
                    print("Tamamlandı", *future.result(), flush=True)
            except BaseException as err:
                for future in futures:
                    future.cancel()
                if not isinstance(err, (KeyboardInterrupt, worker.Cancelled)):
                    worker.fail(conn, run_id, err)
                raise
        worker.publish(conn, run_id, manifest["variantSets"])
        print(f"Reports yayını tamamlandı: {run_id}", flush=True)
    except worker.Cancelled:
        return
    except Exception as err:
        worker.fail(conn, run_id, err)
        raise


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--run-id", required=True, type=uuid.UUID)
    parser.add_argument("--workers", type=int, default=min(6, os.cpu_count() or 1))
    args = parser.parse_args()
    if not 1 <= args.workers <= 32:
        parser.error("--workers must be between 1 and 32")
    with worker.connection() as database:
        run(database, args.run_id, args.workers)

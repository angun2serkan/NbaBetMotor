"""Select an experiment from its persisted scope before any training lock or claim."""
import argparse
import os
import uuid

from training import worker


def select_engine(request):
    scope = request.get("scope")
    if scope is None or scope == "R04-R08":
        return worker
    if scope == "R09":
        from training import r09_worker
        return r09_worker
    raise ValueError(f"Bilinmeyen karşılaştırma kapsamı: {scope}")


def run(conn, run_id, workers):
    record = conn.execute("SELECT requested_settings FROM ml.h2_comparison_runs WHERE id=%s", (run_id,)).fetchone()
    if not record:
        raise ValueError("Karşılaştırma koşusu bulunamadı.")
    select_engine(record[0]).run(conn, run_id, workers)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--run-id", required=True, type=uuid.UUID)
    parser.add_argument("--workers", type=int, default=min(6, os.cpu_count() or 1))
    args = parser.parse_args()
    if not 1 <= args.workers <= 32:
        parser.error("--workers must be between 1 and 32")
    with worker.connection() as database:
        run(database, args.run_id, args.workers)

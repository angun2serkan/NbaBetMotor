"""R12 production entry point. Run or resume daily forecasts; publishing is a separate atomic step."""
import argparse
import json
import os
from pathlib import Path
import sys
import uuid

sys.path.insert(0,str(Path(__file__).resolve().parent / "training"))
from run import manifest, run
from inputs import source_info
import psycopg


def identity(conn, allocation):
    sources, settings = source_info(conn,allocation)
    encoded = json.dumps(manifest(sources,settings),sort_keys=True,ensure_ascii=True)
    return uuid.uuid5(allocation,encoded)


def record_error(run_id):
    # A concurrent resumer may already hold this run's lock. It owns its state from then on.
    with psycopg.connect() as conn:
        owns_lock = conn.execute("SELECT pg_try_advisory_xact_lock(hashtextextended(%s,0))",
                                 (str(run_id),)).fetchone()[0]
        if owns_lock:
            conn.execute("""UPDATE ml.h2_ablation_runs SET status='failed',updated_at=now()
                WHERE id=%s AND status IN ('queued','running')""",(run_id,))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    parser.add_argument("--allocation",required=True,type=uuid.UUID)
    parser.add_argument("--workers",type=int,default=min(8,os.cpu_count() or 1))
    parser.add_argument("--export-npz",action="store_true")
    args = parser.parse_args()
    if not 1 <= args.workers <= 32:
        parser.error("--workers 1–32 aralığında olmalıdır.")
    with psycopg.connect(autocommit=True) as conn:
        run_id = identity(conn,args.allocation)
        workspace = args.workspace.resolve()
        conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",("r12-workspace/"+str(workspace),))
        existing = workspace / "manifest.json"
        if existing.is_file() and json.loads(existing.read_text())["id"] != str(run_id):
            raise ValueError("Bu çalışma dizini başka bir R12 deneyine ait. Ayrı bir dizin seçin.")
        # State transitions and final publication must not interleave with a resumer re-opening the run.
        conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",(str(run_id)+"/publish",))
        try:
            run(workspace,args.allocation,args.workers,args.export_npz)
        except (KeyboardInterrupt,Exception):
            record_error(run_id)
            raise


if __name__ == "__main__":
    main()

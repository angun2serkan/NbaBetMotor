"""Run or resume the prespecified R13 daily candidate forecasts."""
import argparse
import json
import os
from pathlib import Path
import sys
import uuid

sys.path.insert(0,str(Path(__file__).resolve().parent / "training"))
from run import identity,run
import psycopg


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    parser.add_argument("--source",required=True,type=uuid.UUID)
    parser.add_argument("--cached-inputs",type=Path)
    parser.add_argument("--workers",type=int,default=min(8,os.cpu_count() or 1))
    args = parser.parse_args()
    if not 1 <= args.workers <= 32:
        parser.error("--workers 1–32 aralığında olmalıdır.")
    root = args.workspace.resolve()
    with psycopg.connect(autocommit=True) as conn:
        run_id,_,_ = identity(conn,args.source)
        conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",("r13-workspace/"+str(root),))
        conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",(str(run_id)+"/publish",))
        saved = root / "manifest.json"
        if saved.exists() and json.loads(saved.read_text())["id"] != str(run_id):
            raise ValueError("Çalışma dizini başka bir R13 koşusuna ait.")
        try:
            run(root,args.source,args.workers,args.cached_inputs)
        except (KeyboardInterrupt,Exception):
            with psycopg.connect() as status:
                status.execute("UPDATE ml.h2_tuning_runs SET status='failed',updated_at=now() WHERE id=%s AND status='running'",
                               (run_id,))
            raise


if __name__ == "__main__":
    main()

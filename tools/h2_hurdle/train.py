"""Run or resume the preregistered R14 role and two-stage minute experiments."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path
import sys
import uuid

sys.path.insert(0,str(Path(__file__).resolve().parent/"training"))
from run import jobs,manifest,run
from inputs import source_info
import psycopg


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    parser.add_argument("--tuning",type=uuid.UUID,default=uuid.UUID("ca7dd542-9935-51ab-ac00-7497291d741a"))
    parser.add_argument("--usage",type=uuid.UUID,default=uuid.UUID("2f2be7ed-e75d-5427-b3f7-c4de8aab2f5f"))
    parser.add_argument("--cached-inputs",type=Path)
    parser.add_argument("--workers",type=int,default=min(8,os.cpu_count() or 1))
    args = parser.parse_args()
    if not 1 <= args.workers <= 32:
        parser.error("--workers must be between 1 and 32.")
    root = args.workspace.resolve()
    root.mkdir(parents=True,exist_ok=True)
    with psycopg.connect(autocommit=True) as conn:
        conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",("r14b-workspace/"+str(root),))
        saved = root/"manifest.json"
        if saved.exists():
            note = json.loads(saved.read_text())
            status = conn.execute("SELECT status FROM ml.h2_hurdle_runs WHERE id=%s",(note["id"],)).fetchone()
            if status and status[0]=="completed":
                settings,sources = source_info(conn,args.tuning,args.usage)
                hashes = {str(year):dict(
                    source=sha256((root/"inputs"/f"{year}.pkl").read_bytes()).hexdigest(),
                    features=sha256((root/"features"/f"{year}.pkl").read_bytes()).hexdigest(),
                    choices=sha256((root/"features"/f"{year}-choices.json").read_bytes()).hexdigest())
                    for year in (2023,2024,2025,2026)}
                current = manifest(settings,sources,hashes)
                identity = uuid.uuid5(args.tuning,json.dumps(current,sort_keys=True,ensure_ascii=True))
                if str(identity)==note["id"]:
                    pending,total,done = jobs(conn,root,identity)
                    if pending or done!=total:
                        raise ValueError("A completed publication has an incomplete training archive.")
                    print(f"R14b {identity}: completed publication unchanged; {done}/{total} checkpoints.",flush=True)
                    return
        run(root,args.tuning,args.usage,args.workers,args.cached_inputs)


if __name__ == "__main__":
    main()

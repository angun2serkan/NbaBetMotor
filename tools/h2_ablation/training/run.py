"""Persist strictly prior-day, within-season matched model fits for R12. Resume by omitting completed days."""
import argparse
from concurrent.futures import ProcessPoolExecutor, as_completed
from functools import lru_cache
import hashlib
import json
import os
from pathlib import Path
import sys
import time
import uuid

for name in ("OPENBLAS_NUM_THREADS", "OMP_NUM_THREADS", "MKL_NUM_THREADS", "VECLIB_MAXIMUM_THREADS"):
    os.environ[name] = "1"

from checkpoint import pack, unpack
from design import COMPARISON, FULL, VARIANTS, description
from inputs import YEARS, input_signature, prepare, source_info
from models import DEFAULT_PARAMETERS, FIXED_SETTINGS, MIN_TRAINING_ROWS, SEED, predict, resolve_parameters
from worker import versions
import numpy as np
import pandas as pd
import psycopg
from psycopg.types.json import Jsonb

PUBLICATION_VERSION = "r12-paired-allocation-v1"


def manifest(sources, settings):
    digest = hashlib.sha256(input_signature().encode())
    for path in (Path(__file__), Path(__file__).with_name("checkpoint.py"), COMPARISON / "training" / "models.py"):
        digest.update(path.read_bytes())
    return {**description(), "parameters": resolve_parameters(settings["parameters"]), "fixedParameters": FIXED_SETTINGS,
            "seed": SEED, "versions": versions(), "minimumTrainingRows": MIN_TRAINING_ROWS,
            "sources": sources, "trainingCodeHash": digest.hexdigest(), "publicationVersion": PUBLICATION_VERSION,
            "fullTrainingPopulation": "all full-model features and prior observed H2, current season only",
            "operationalFallback": "R11 raw B2 for missing player forecast before projection",
            "cutoff": "strictly earlier NBA game days within season; forecasts persisted without outcomes"}


@lru_cache(maxsize=1)
def season_arrays(path):
    f = pd.read_pickle(path)
    x = np.ascontiguousarray(f[list(FULL)].to_numpy(dtype=float))
    days = f.gameDate.to_numpy(dtype="U10")
    target = f.actualH2Seconds.to_numpy(dtype=float)
    learn = np.isfinite(x).all(axis=1) & np.isfinite(target)
    first, count = np.unique(days, return_index=True)[1], np.unique(days, return_counts=True)[1]
    positions = {days[i]: (i, i + n) for i,n in zip(first,count,strict=True)}
    key = f[["gameId","teamSeasonId","playerId"]].to_numpy(dtype=np.int64)
    return x, x[learn], target[learn], days[learn], key, positions


def fit_days(root, run_id, year, model, variant, dates, params):
    path = root / "inputs" / f"{year}.pkl"
    x, train_x, train_y, past_days, identities, positions = season_arrays(path)
    columns = [FULL.index(c) for c in VARIANTS[variant]]
    # Contiguous prefix per day: no same-day label can enter a fit.
    selected = np.ascontiguousarray(train_x[:, columns])
    key = (run_id,year,model,variant)
    with psycopg.connect(autocommit=True) as conn:
        for day in dates:
            start, end = positions[day]
            today = x[start:end][:,columns]
            valid = np.isfinite(today).all(axis=1)
            cutoff = int(past_days.searchsorted(day,side="left"))
            output = np.full(end-start,np.nan)
            if cutoff >= MIN_TRAINING_ROWS and valid.any():
                output[valid] = predict(model,params,selected[:cutoff],train_y[:cutoff],today[valid])
            payload = pack(identities[start:end], output)
            with conn.transaction():
                result = conn.execute("""INSERT INTO ml.h2_ablation_days
                    (run_id,season,model,variant,day,training_count,player_count,forecast_payload)
                    VALUES(%s,%s,%s,%s,%s,%s,%s,%s) ON CONFLICT DO NOTHING RETURNING 1""",
                    (*key, day, cutoff, len(output), payload)).fetchone()
                if result:
                    conn.execute("""UPDATE ml.h2_ablation_runs SET completed_units=completed_units+1,updated_at=now()
                        WHERE id=%s""", (run_id,))
                else:
                    old = conn.execute("""SELECT training_count,player_count,forecast_payload FROM ml.h2_ablation_days
                        WHERE (run_id,season,model,variant,day)=(%s,%s,%s,%s,%s)""", (*key,day)).fetchone()
                    if (old[0],old[1],bytes(old[2])) != (cutoff,len(output),payload):
                        raise ValueError("Aynı kimlikte farklı bir günlük tahmin bulundu.")
    return len(dates)


def jobs(conn, root, run_id):
    finished = set(conn.execute("""SELECT season,model,variant,day::text FROM ml.h2_ablation_days
        WHERE run_id=%s""", (run_id,)).fetchall())
    scheduled = []
    dates_per_season = {}
    for year in YEARS:
        f = pd.read_pickle(root / "inputs" / f"{year}.pkl")
        dates = sorted(f.loc[f.isScored,"gameDate"].unique().tolist())
        dates_per_season[year] = dates
        for model in DEFAULT_PARAMETERS:
            for variant, features in VARIANTS.items():
                pending = [d for d in dates if (year,model,variant,d) not in finished]
                # Work units are independent. Prioritise expensive long-prefix fits to avoid a long idle tail.
                batch_size = 16 if model in ("random_forest","ebm") else 32
                for i in range(0,len(pending),batch_size):
                    part = pending[i:i+batch_size]
                    cost = len(part) * (.25 + dates.index(part[-1])/len(dates)) * len(features)
                    cost *= {"ridge": .01, "random_forest": 1, "catboost": .25, "ebm": 3}[model]
                    scheduled.append((cost, year, model, variant, part))
    total = sum(map(len,dates_per_season.values())) * len(VARIANTS) * len(DEFAULT_PARAMETERS)
    if any(year not in dates_per_season or model not in DEFAULT_PARAMETERS or variant not in VARIANTS
           or day not in dates_per_season[year] for year,model,variant,day in finished):
        raise ValueError("Deney takvimine ait olmayan kontrol noktası var.")
    return sorted(scheduled, reverse=True, key=lambda job:job[0]), total, len(finished)


def export(root, run_id):
    with psycopg.connect() as conn:
        for year in YEARS:
            frame = pd.read_pickle(root / "inputs" / f"{year}.pkl")
            ids = frame.loc[frame.isScored,["gameId","teamSeasonId","playerId"]].to_numpy()
            row = np.flatnonzero(frame.isScored.to_numpy())
            for model in DEFAULT_PARAMETERS:
                directory = root / "predictions" / str(year) / model
                directory.mkdir(parents=True,exist_ok=True)
                for variant in VARIANTS:
                    packets = [unpack(p) for (p,) in conn.execute("""SELECT forecast_payload FROM ml.h2_ablation_days
                        WHERE run_id=%s AND season=%s AND model=%s AND variant=%s ORDER BY day""", (run_id,year,model,variant))]
                    data = np.concatenate(packets)
                    if len(data) != len(row) or any(not np.array_equal(data[key], ids[:,i]) for i,key in enumerate(("game","team","player"))):
                        raise ValueError("Tahmin paketi oyuncu-maç kapsamı uyuşmuyor.")
                    path = directory / (variant + ".npz")
                    tmp = path.with_suffix(".partial.npz")
                    np.savez_compressed(tmp,row=row,prediction=data["prediction"])
                    tmp.replace(path)


def run(root, allocation, workers, export_npz):
    prepare(root,allocation)
    with psycopg.connect(autocommit=True) as conn:
        sources, settings = source_info(conn,allocation)
        spec = manifest(sources,settings)
        signature = json.dumps(spec,sort_keys=True,ensure_ascii=True)
        run_id = uuid.uuid5(allocation,signature)
        conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))", (str(run_id),))
        pending, total, done = jobs(conn,root,run_id)
        conn.execute("""INSERT INTO ml.h2_ablation_runs
            (id,source_allocation_id,settings,status,completed_units,total_units,unit_label)
            VALUES(%s,%s,%s,'running',%s,%s,'gün / model / girdi sürümü') ON CONFLICT(id) DO NOTHING""",
            (run_id,allocation,Jsonb(spec),done,total))
        existing = conn.execute("SELECT settings,total_units,status FROM ml.h2_ablation_runs WHERE id=%s", (run_id,)).fetchone()
        if existing[0] != json.loads(signature) or existing[1] != total:
            raise ValueError("Kaydedilmiş deney ayarları uyuşmuyor.")
        if existing[2] != "completed":
            conn.execute("UPDATE ml.h2_ablation_runs SET status='running',completed_units=%s,updated_at=now() WHERE id=%s",
                         (done,run_id))
        (root / "manifest.json").write_text(json.dumps({"id":str(run_id),"sourceAllocationId":str(allocation),
            "totalUnits":total, **spec},ensure_ascii=False,indent=2))
        print(f"R12 {run_id} | {done}/{total} | {workers} workers | {len(VARIANTS)} variants",flush=True)
        if pending:
            with ProcessPoolExecutor(max_workers=workers) as executor:
                tasks = [executor.submit(fit_days,root,run_id,y,m,v,dates,spec["parameters"][m])
                         for _,y,m,v,dates in pending]
                next_log = time.monotonic()
                for task in as_completed(tasks):
                    done += task.result()
                    if time.monotonic() >= next_log:
                        print(f"R12 {done}/{total} günlük tahmin kaydedildi.",flush=True)
                        next_log = time.monotonic()+30
        if done != total:
            raise ValueError("Günlük tahmin kapsamı eksik.")
        if export_npz:
            export(root,run_id)
        print(f"R12 {run_id} tüm {total} kontrol noktası hazır.",flush=True)
        return run_id


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace", required=True, type=Path)
    parser.add_argument("--allocation", required=True, type=uuid.UUID)
    parser.add_argument("--workers", type=int, default=min(8,os.cpu_count() or 1))
    parser.add_argument("--export-npz", action="store_true")
    args = parser.parse_args()
    if not 1 <= args.workers <= 32:
        parser.error("--workers 1–32 aralığında olmalıdır.")
    run(args.workspace,args.allocation,args.workers,args.export_npz)

"""Daily fits for every R13 candidate, with within-season and feature-set-specific history."""
from concurrent.futures import ProcessPoolExecutor, as_completed
from functools import lru_cache
from hashlib import sha256
import json
import os
from pathlib import Path
import time
import uuid

for name in ("OPENBLAS_NUM_THREADS", "OMP_NUM_THREADS", "MKL_NUM_THREADS", "VECLIB_MAXIMUM_THREADS"):
    os.environ[name] = "1"

from checkpoint import pack
from design import ABLATION, COMPARISON, FEATURE_SETS, PRESETS, description
from inputs import YEARS, prepare, source_info
from models import MIN_TRAINING_ROWS, SEED, predict
from worker import versions
import numpy as np
import pandas as pd
import psycopg
from psycopg.types.json import Jsonb


def manifest(sources, verification):
    digest = sha256()
    files = (Path(__file__), Path(__file__).with_name("checkpoint.py"), Path(__file__).with_name("design.py"),
             Path(__file__).with_name("inputs.py"), COMPARISON / "training" / "models.py")
    for path in files:
        digest.update(path.read_bytes())
    return dict(**description(), sources=sources, sourceInputSha256=verification["inputSha256"],
        minimumTrainingRows=MIN_TRAINING_ROWS, seed=SEED, versions=versions(), trainingCodeHash=digest.hexdigest(),
        publicationVersion="r13-prior-only-tuning-v1", fallback="R11 raw B2 per missing player before whole-team allocation",
        trainingEligibility="own feature-set complete prior rows, same season, known H2",
        scoredCutoff="2023-01-01", candidatePackets="identity and raw prediction only; no current outcomes")


@lru_cache(maxsize=3)
def season_arrays(path, feature_set):
    frame = pd.read_pickle(path)
    x = np.ascontiguousarray(frame[list(FEATURE_SETS[feature_set])].to_numpy(dtype=float))
    days = frame.gameDate.to_numpy(dtype="U10")
    target = frame.actualH2Seconds.to_numpy(dtype=float)
    eligible = np.isfinite(x).all(axis=1) & np.isfinite(target)
    unique, first, count = np.unique(days, return_index=True, return_counts=True)
    positions = {day:(int(start),int(start+n)) for day,start,n in zip(unique,first,count,strict=True)}
    identities = frame[["gameId","teamSeasonId","playerId"]].to_numpy(dtype=np.int64)
    return x, np.ascontiguousarray(x[eligible]), target[eligible], days[eligible], identities, positions


def fit_days(root, run_id, year, model, feature_set, preset, dates):
    path = root / "inputs" / f"{year}.pkl"
    x, history_x, history_y, past_days, identities, positions = season_arrays(path, feature_set)
    key = (run_id,year,model,feature_set,preset)
    params = PRESETS[model][preset]
    with psycopg.connect(autocommit=True) as conn:
        for day in dates:
            started = time.perf_counter()
            start, end = positions[day]
            current = x[start:end]
            known = np.isfinite(current).all(axis=1)
            cutoff = int(past_days.searchsorted(day,side="left"))
            forecasts = np.full(end-start,np.nan)
            if cutoff >= MIN_TRAINING_ROWS and known.any():
                forecasts[known] = predict(model,params,history_x[:cutoff],history_y[:cutoff],current[known])
            elapsed = (time.perf_counter()-started)*1000
            payload = pack(identities[start:end],forecasts)
            with conn.transaction():
                inserted = conn.execute("""INSERT INTO ml.h2_tuning_days
                    (run_id,season,model,feature_set,preset,day,training_count,player_count,forecast_payload,elapsed_ms)
                    VALUES(%s,%s,%s,%s,%s,%s,%s,%s,%s,%s) ON CONFLICT DO NOTHING RETURNING 1""",
                    (*key,day,cutoff,len(forecasts),payload,elapsed)).fetchone()
                if inserted:
                    conn.execute("""UPDATE ml.h2_tuning_runs SET completed_units=completed_units+1,updated_at=now()
                        WHERE id=%s""",(run_id,))
                else:
                    old = conn.execute("""SELECT training_count,player_count,forecast_payload FROM ml.h2_tuning_days
                        WHERE (run_id,season,model,feature_set,preset,day)=(%s,%s,%s,%s,%s,%s)""",(*key,day)).fetchone()
                    if (old[0],old[1],bytes(old[2])) != (cutoff,len(forecasts),payload):
                        raise ValueError("Günlük tahmin yeniden çalıştırıldığında değişti.")
    return len(dates)


def jobs(conn, root, run_id):
    existing = set(conn.execute("""SELECT season,model,feature_set,preset,day::text
        FROM ml.h2_tuning_days WHERE run_id=%s""",(run_id,)).fetchall())
    pending, expected = [], set()
    for year in YEARS:
        frame = pd.read_pickle(root / "inputs" / f"{year}.pkl")
        dates = sorted(frame.loc[frame.isScored,"gameDate"].unique().tolist())
        for model,candidates in PRESETS.items():
            for feature_set,columns in FEATURE_SETS.items():
                for preset in candidates:
                    expected.update((year,model,feature_set,preset,d) for d in dates)
                    missing = [d for d in dates if (year,model,feature_set,preset,d) not in existing]
                    batch_size = 12 if model in ("random_forest","ebm") else 24
                    for start in range(0,len(missing),batch_size):
                        batch = missing[start:start+batch_size]
                        weight = len(batch) * (.2+dates.index(batch[-1])/len(dates)) * len(columns)
                        weight *= {"ridge":.01,"random_forest":1.,"catboost":.3,"ebm":1.5}[model]
                        weight *= {"default":1.,"balanced":2.1,"flexible":4.0}[preset]
                        pending.append((weight,year,model,feature_set,preset,batch))
    if not existing.issubset(expected):
        raise ValueError("Beklenmeyen günlük deney kaydı var.")
    return sorted(pending,reverse=True,key=lambda item:item[0]),len(expected),len(existing)


def identity(conn, source):
    allocation, sources, verification = source_info(conn,source)
    settings = manifest(sources,verification)
    encoded = json.dumps(settings,sort_keys=True,ensure_ascii=True)
    return uuid.uuid5(source,encoded),allocation,settings


def run(root, source, workers, cached_inputs=None):
    prepare(root,source,cached_inputs)
    with psycopg.connect(autocommit=True) as conn:
        run_id,allocation,settings = identity(conn,source)
        conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",(str(run_id),))
        pending,total,done = jobs(conn,root,run_id)
        conn.execute("""INSERT INTO ml.h2_tuning_runs
            (id,source_ablation_id,source_allocation_id,settings,status,completed_units,total_units,unit_label)
            VALUES(%s,%s,%s,%s,'running',%s,%s,'gün / model / girdi kümesi / ayar') ON CONFLICT DO NOTHING""",
            (run_id,source,allocation,Jsonb(settings),done,total))
        old = conn.execute("SELECT settings,total_units,status FROM ml.h2_tuning_runs WHERE id=%s",(run_id,)).fetchone()
        if old[0] != json.loads(json.dumps(settings)) or old[1] != total:
            raise ValueError("Kaydedilmiş R13 koşusunun ayarları uyuşmuyor.")
        if old[2] != "completed":
            conn.execute("UPDATE ml.h2_tuning_runs SET status='running',completed_units=%s,updated_at=now() WHERE id=%s",
                         (done,run_id))
        (root / "manifest.json").write_text(json.dumps(dict(id=str(run_id),sourceAllocationId=str(allocation),
            totalUnits=total,**settings),ensure_ascii=False,indent=2))
        print(f"R13 {run_id} | {done}/{total} | {workers} workers",flush=True)
        if pending:
            with ProcessPoolExecutor(max_workers=workers) as executor:
                tasks = [executor.submit(fit_days,root,run_id,y,m,f,p,days) for _,y,m,f,p,days in pending]
                next_log = time.monotonic()
                for task in as_completed(tasks):
                    done += task.result()
                    if time.monotonic() >= next_log:
                        print(f"R13 {done}/{total} günlük aday tahmini kaydedildi.",flush=True)
                        next_log = time.monotonic()+30
        if done != total:
            raise ValueError("Günlük aday tahmin arşivi eksik.")
        print(f"R13 {run_id}: {total} kontrol noktası hazır.",flush=True)
        return run_id

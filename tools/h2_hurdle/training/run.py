"""Resumable daily, same-season R14 role/hurdle forecasts with shared component fits."""
from concurrent.futures import ProcessPoolExecutor, as_completed
from functools import lru_cache
from hashlib import sha256
from importlib.metadata import version
import json
import os
from pathlib import Path
import time
import uuid

for name in ("OPENBLAS_NUM_THREADS","OMP_NUM_THREADS","MKL_NUM_THREADS","VECLIB_MAXIMUM_THREADS"):
    os.environ[name] = "1"

from checkpoint import pack
from design import COMPARISON,FEATURES,FULL,MIN_TRAINING_ROWS,MODELS,VARIANTS,YEARS,description
from estimators import duration_predict,probability_predict
from inputs import prepare
import numpy as np
import pandas as pd
import psycopg
from psycopg.types.json import Jsonb


def manifest(settings,sources,hashes):
    digest = sha256()
    for name in ("run.py","checkpoint.py","design.py","estimators.py","inputs.py"):
        digest.update(Path(__file__).with_name(name).read_bytes())
    for name in ("models.py","features.py"):
        digest.update((COMPARISON/"training"/name).read_bytes())
    digest.update((COMPARISON/"r09_features.py").read_bytes())
    return dict(**description(),sources=sources,inputSha256=hashes,sourceInputSha256=settings["sourceInputSha256"],
        versions={name:version(name) for name in ("numpy","pandas","scikit-learn","catboost","interpret-core","psycopg")},
        trainingCodeHash=digest.hexdigest(),publicationVersion="r14-role-hurdle-v1",
        scoredCutoff="2023-01-01",elapsedPolicy="Shared daily component fitting cost divided equally among six variant packets.",
        candidatePackets="game/team/player identities, raw point, participation probability and positive conditional mean; no current outcomes")


@lru_cache(maxsize=4)
def arrays(path):
    frame = pd.read_pickle(path)
    x = np.ascontiguousarray(frame[list(FULL)].to_numpy(dtype=float))
    y = frame.actualH2Seconds.to_numpy(dtype=float)
    days = frame.gameDate.to_numpy(dtype="U10")
    if np.any(days[1:] < days[:-1]):
        raise ValueError("Season rows are not chronologically sorted.")
    eligible = np.isfinite(x).all(axis=1) & np.isfinite(y)
    unique,first,count = np.unique(days,return_index=True,return_counts=True)
    positions = {day:(int(start),int(start+n)) for day,start,n in zip(unique,first,count,strict=True)}
    identities = frame[["gameId","teamSeasonId","playerId"]].to_numpy(dtype=np.int64)
    return x,np.ascontiguousarray(x[eligible]),y[eligible],days[eligible],identities,positions


def forecasts(root,year,model,day,parameters):
    x,history_x,history_y,past_days,identities,positions = arrays(root/"features"/f"{year}.pkl")
    start,end = positions[day]
    current = x[start:end]
    known = np.isfinite(current).all(axis=1)
    cutoff = int(past_days.searchsorted(day,side="left"))
    past_x,past_y = history_x[:cutoff],history_y[:cutoff]
    positives = past_y > 0
    positive_count = int(positives.sum())
    components = {}
    def output():
        return np.full(end-start,np.nan)
    point = output()
    if cutoff >= MIN_TRAINING_ROWS and known.any():
        point[known] = duration_predict(model,parameters,past_x,past_y,current[known])
    for key,columns in FEATURES.items():
        indexes = [FULL.index(column) for column in columns]
        probability,positive = output(),output()
        if cutoff >= MIN_TRAINING_ROWS and known.any():
            probability[known] = probability_predict(model,parameters,past_x[:,indexes],(past_y>0).astype(int),current[known][:,indexes])
        if positive_count >= MIN_TRAINING_ROWS and known.any():
            positive[known] = duration_predict(model,parameters,past_x[positives][:,indexes],past_y[positives],current[known][:,indexes],positive=True)
        components[key] = probability,positive
    packets = {}
    for variant,specification in VARIANTS.items():
        probability,positive = output(),output()
        prediction = point.copy()
        if "probability" in specification:
            probability = components[specification["probability"]][0]
            positive = components[specification["positive"]][1]
            prediction = probability*positive
        packets[variant] = pack(identities[start:end],prediction,probability,positive)
    return cutoff,positive_count,end-start,packets


def fit_days(root,run_id,year,model,dates):
    choices = json.loads((root/"features"/f"{year}-choices.json").read_text())[model]
    with psycopg.connect(autocommit=True) as conn:
        for day in dates:
            started = time.perf_counter()
            count,positive_count,players,packets = forecasts(root,year,model,day,choices[day]["parameters"])
            elapsed = (time.perf_counter()-started)*1000/len(VARIANTS)
            with conn.transaction():
                inserted = 0
                for variant,payload in packets.items():
                    key = run_id,year,model,variant,day
                    new = conn.execute("""INSERT INTO ml.h2_hurdle_days
                        (run_id,season,model,variant,day,training_count,positive_count,player_count,forecast_payload,elapsed_ms)
                        VALUES(%s,%s,%s,%s,%s,%s,%s,%s,%s,%s) ON CONFLICT DO NOTHING RETURNING 1""",
                        (*key,count,positive_count,players,payload,elapsed)).fetchone()
                    if new:
                        inserted += 1
                    else:
                        old = conn.execute("""SELECT training_count,positive_count,player_count,forecast_payload FROM ml.h2_hurdle_days
                            WHERE (run_id,season,model,variant,day)=(%s,%s,%s,%s,%s)""",key).fetchone()
                        if (old[0],old[1],old[2],bytes(old[3])) != (count,positive_count,players,payload):
                            raise ValueError("A resumed daily component forecast differs from its checkpoint.")
                if inserted:
                    conn.execute("UPDATE ml.h2_hurdle_runs SET completed_units=completed_units+%s,updated_at=now() WHERE id=%s",(inserted,run_id))
    return len(dates)*len(VARIANTS)


def jobs(conn,root,run_id):
    existing = set(conn.execute("SELECT season,model,variant,day::text FROM ml.h2_hurdle_days WHERE run_id=%s",(run_id,)).fetchall())
    expected,pending = set(),[]
    for year in YEARS:
        frame = pd.read_pickle(root/"features"/f"{year}.pkl")
        dates = sorted(frame.loc[frame.isScored,"gameDate"].unique().tolist())
        choices = json.loads((root/"features"/f"{year}-choices.json").read_text())
        for model in MODELS:
            missing = []
            for day in dates:
                keys = {(year,model,variant,day) for variant in VARIANTS}
                expected.update(keys)
                saved = len(keys & existing)
                if saved not in (0,len(VARIANTS)):
                    raise ValueError("An incomplete atomic daily variant group is present.")
                if not saved:
                    missing.append(day)
            size = 8 if model in ("ebm","random_forest") else 16
            for start in range(0,len(missing),size):
                batch = missing[start:start+size]
                multiplier = sum({"default":1.,"balanced":2.1,"flexible":4.}[choices[model][day]["preset"]] for day in batch)
                weight = multiplier*(.2+dates.index(batch[-1])/len(dates))*{"ridge":.01,"random_forest":1.,"catboost":.4,"ebm":1.4}[model]
                pending.append((weight,year,model,batch))
    if not existing.issubset(expected):
        raise ValueError("Unexpected daily hurdle records are present.")
    return sorted(pending,reverse=True,key=lambda item:item[0]),len(expected),len(existing)


def run(root,tuning,usage,workers,cached_inputs=None):
    settings,sources,hashes = prepare(root,tuning,usage,cached_inputs)
    specification = manifest(settings,sources,hashes)
    run_id = uuid.uuid5(tuning,json.dumps(specification,sort_keys=True,ensure_ascii=True))
    with psycopg.connect(autocommit=True) as conn:
        conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",(str(run_id),))
        pending,total,done = jobs(conn,root,run_id)
        conn.execute("""INSERT INTO ml.h2_hurdle_runs
            (id,source_tuning_id,source_usage_id,settings,status,completed_units,total_units,unit_label)
            VALUES(%s,%s,%s,%s,'running',%s,%s,'gün / model / karşılaştırma') ON CONFLICT DO NOTHING""",
            (run_id,tuning,usage,Jsonb(specification),done,total))
        old = conn.execute("SELECT settings,total_units FROM ml.h2_hurdle_runs WHERE id=%s",(run_id,)).fetchone()
        if old[0] != json.loads(json.dumps(specification)) or old[1] != total:
            raise ValueError("Saved hurdle settings differ from the frozen definition.")
        conn.execute("UPDATE ml.h2_hurdle_runs SET status='running',completed_units=%s,updated_at=now() WHERE id=%s",(done,run_id))
        (root/"manifest.json").write_text(json.dumps(dict(id=str(run_id),totalUnits=total,**specification),ensure_ascii=False,indent=2))
        print(f"R14b {run_id} | {done}/{total} | {workers} workers",flush=True)
        try:
            if pending:
                with ProcessPoolExecutor(max_workers=workers) as executor:
                    tasks = [executor.submit(fit_days,root,run_id,year,model,dates) for _,year,model,dates in pending]
                    next_log = time.monotonic()
                    for task in as_completed(tasks):
                        done += task.result()
                        if time.monotonic() >= next_log:
                            print(f"R14b {done}/{total} günlük varyant tahmini kaydedildi.",flush=True)
                            next_log = time.monotonic()+30
            if done != total:
                raise ValueError("The daily hurdle forecast archive is incomplete.")
        except BaseException:
            conn.execute("UPDATE ml.h2_hurdle_runs SET status='failed',updated_at=now() WHERE id=%s",(run_id,))
            raise
        # Publication marks the run completed after allocation, calibration and reports are verified.
        print(f"R14b {run_id}: {total} kontrol noktası hazır.",flush=True)
        return run_id

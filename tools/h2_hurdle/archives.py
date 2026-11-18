"""Identity-checked source adapters and exact R11 point projection."""
from pathlib import Path
from hashlib import sha256
import json
import sys
import zlib

import numpy as np
import pandas as pd

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from h2_allocation.reference import allocate,input_score
from training.checkpoint import unpack
from study import YEARS,TRAINED

KEYS = ["gameId","teamSeasonId","playerId"]


def require(condition,message):
    if not condition:
        raise ValueError(message)


def load(conn,root,run):
    metadata = conn.execute("SELECT source_usage_id,source_tuning_id,settings FROM ml.h2_hurdle_runs WHERE id=%s",(run,)).fetchone()
    require(metadata is not None,"Hurdle run not found")
    usage,tuning,settings = metadata
    frames = []
    metadata_file=json.loads((root/"training-metadata.json").read_text())
    require(metadata_file["runId"]==str(run) and metadata_file["sourceTuningId"]==str(tuning),"Training metadata lineage changed")
    metadata={f"{row['model']}/{row['day']}":row for row in metadata_file["days"]}
    require(len(metadata)==len(metadata_file["days"]),"Duplicate training metadata days")
    verified_metadata=set()
    for year in YEARS:
        feature_path=root/"features"/f"{year}.pkl"
        choice_path=root/"features"/f"{year}-choices.json"
        require(sha256(feature_path.read_bytes()).hexdigest()==settings["inputSha256"][str(year)]["features"],"Pinned role features changed")
        require(sha256(choice_path.read_bytes()).hexdigest()==settings["inputSha256"][str(year)]["choices"],"Pinned past-selected choices changed")
        choices=json.loads(choice_path.read_text())
        f = pd.read_pickle(feature_path)
        eligible=np.isfinite(f[settings["featureColumns"]["role_margin"]].to_numpy(dtype=float)).all(axis=1)&np.isfinite(f.actualH2Seconds.to_numpy())
        past_days=f.loc[eligible,"gameDate"].to_numpy(dtype="U10")
        positive_days=f.loc[eligible&(f.actualH2Seconds>0),"gameDate"].to_numpy(dtype="U10")
        require(np.all(past_days[1:]>=past_days[:-1]),"Training rows out of order")
        for day in f.loc[f.isScored,"gameDate"].unique():
            count=int(np.searchsorted(past_days,day,side="left"))
            positive=int(np.searchsorted(positive_days,day,side="left"))
            for model in choices:
                key=f"{model}/{day}"
                record=metadata[key];preset=choices[model][day]
                require(record["season"]==year and record["trainingCount"]==count and record["positiveCount"]==positive,
                        "Training metadata sample count changed")
                require(record["trainLastDay"]==(str(past_days[count-1]) if count else None) and
                        record["positiveTrainLastDay"]==(str(positive_days[positive-1]) if positive else None),
                        "Training metadata cutoff changed")
                require(record["preset"]==preset["preset"] and
                        all(record["regressorParameters"].get(k)==v for k,v in preset["parameters"].items()),
                        "Training parameter lineage changed")
                verified_metadata.add(key)
    
        f = pd.read_pickle(feature_path)
        frames.append(f.loc[f.isScored].copy())
    require(verified_metadata==metadata.keys(),"Training metadata dates do not match scored scope")
    frame = pd.concat(frames,ignore_index=True)
    mapping = {(int(g),int(t),int(p)):(int(i),actual,str(day),margin) for i,g,t,p,actual,day,margin in conn.execute(
        "SELECT row_id,game_id,team_id,player_id,actual,day,margin FROM ml.h2_usage_rows WHERE run_id=%s",(usage,))}
    row_ids, margins = [], []
    for row in frame.itertuples():
        value = mapping.pop((row.gameId,row.teamSeasonId,row.playerId),None)
        require(value is not None and value[1]==row.actualH2Seconds and value[2]==str(row.gameDate),"Source labels/identities changed")
        row_ids.append(value[0])
        margins.append(float(value[3]) if value[3] is not None else np.nan)
    require(not mapping and len(frame)==110942,"Scored source candidate coverage changed")
    frame["row_id"] = row_ids
    frame["margin"] = margins
    frame.sort_values("row_id",inplace=True)
    frame.reset_index(drop=True,inplace=True)
    require(np.array_equal(frame.row_id.to_numpy(),np.arange(len(frame))),"Source row indices are not contiguous")
    rows = conn.execute("""SELECT f.row_id,f.raw::text,f.allocated FROM ml.h2_usage_sources s
        JOIN ml.h2_usage_forecasts f USING(run_id,source_id)
        WHERE s.run_id=%s AND s.key='r11/b2/reference' ORDER BY f.row_id""",(usage,)).fetchall()
    require(len(rows)==len(frame),"Exact B2 reference missing")
    b2 = np.array([float(r[1]) for r in rows])
    b2_text = [r[1] for r in rows]
    b2_exact = [input_score(value) for value in b2_text]
    b2_allocated = np.array([r[2] for r in rows],dtype=np.int16)
    return frame,dict(usage=usage,tuning=tuning,settings=settings,b2=b2,b2_text=b2_text,
                      b2_exact=b2_exact,b2_allocated=b2_allocated,training_metadata=metadata,
                      metadata_hash=sha256((root/"training-metadata.json").read_bytes()).hexdigest())


def core_reference(conn,usage,model,count):
    rows = conn.execute("""SELECT f.row_id,f.raw::text,f.allocated,f.fallback FROM ml.h2_usage_sources s
        JOIN ml.h2_usage_forecasts f USING(run_id,source_id)
        WHERE s.run_id=%s AND s.key=%s ORDER BY f.row_id""",(usage,f"r13/{model}/core/tuned")).fetchall()
    require(len(rows)==count,"Original R13 core source missing")
    return dict(text=[r[1] for r in rows],raw=np.array([float(r[1]) for r in rows]),
                allocated=np.array([r[2] for r in rows],dtype=np.int16),fallback=np.array([r[3] for r in rows]))


def packets(conn,run,model,frame):
    """Read six variant arrays, asserting exact original row sequence."""
    grid = frame.groupby("gameDate",sort=False).indices
    identities = frame[KEYS].to_numpy()
    outputs = {v:{name:np.full(len(frame),np.nan) for name in ("prediction","probability","positive_mean")} for v in TRAINED}
    seen = set()
    for day,variant,count,payload in conn.execute("""SELECT day::text,variant,player_count,forecast_payload
            FROM ml.h2_hurdle_days WHERE run_id=%s AND model=%s ORDER BY day,variant""",(run,model)):
        require(variant in TRAINED and day in grid and (day,variant) not in seen,"Unexpected/duplicate hurdle packet")
        members = grid[day]
        value = unpack(payload)
        require(len(value)==count==len(members),"Hurdle packet player count differs")
        for col,name in enumerate(("game","team","player")):
            require(np.array_equal(value[name],identities[members,col]),"Hurdle packet identity sequence differs")
        for name in outputs[variant]:
            require(not np.isinf(value[name]).any(),"Infinite hurdle component")
            outputs[variant][name][members] = value[name]
        seen.add((day,variant))
    require(len(seen)==len(grid)*len(TRAINED),"Hurdle training archive incomplete")
    for values in outputs.values():
        for name,maximum in (("prediction",1440),("positive_mean",1440),("probability",1)):
            finite = np.isfinite(values[name])
            require(np.all((values[name][finite]>=0)&(values[name][finite]<=maximum)),"Hurdle component out of bounds")
    return outputs


def project(raw,players,teams,b2,b2_exact,b2_allocated):
    """Return exact raw decimal text, operational point and missing flag."""
    fallback = ~np.isfinite(raw)
    text = [None if missing else str(float(v)) for v,missing in zip(raw,fallback,strict=True)]
    output = np.empty(len(raw),dtype=np.int16)
    for members in teams:
        if fallback[members].all():
            output[members] = b2_allocated[members]
        else:
            scores = {int(players[i]):b2_exact[i] if fallback[i] else input_score(text[i]) for i in members}
            allocated = allocate(scores)
            require(allocated is not None,"Point team projection unavailable")
            output[members] = [allocated[int(players[i])] for i in members]
    # Keep exact B2 strings on fallback, including System.Decimal precision.
    from h2_allocation.reference import encode_seconds
    for i in np.flatnonzero(fallback):
        text[i] = encode_seconds(b2_exact[i])
    return dict(text=text,raw=np.where(fallback,b2,raw),allocated=output,fallback=fallback)

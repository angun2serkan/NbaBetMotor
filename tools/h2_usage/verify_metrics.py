"""Check live R14 filter/group metrics with independent Python calculations."""
import argparse
from decimal import Decimal
import json
from math import ceil, isclose, sqrt
from pathlib import Path
from urllib.parse import urlencode
from urllib.request import urlopen
import uuid

import numpy as np
import psycopg
from psycopg.rows import dict_row


def require(ok,message):
    if not ok:
        raise ValueError(message)


def same(actual,expected,field):
    if actual is None or expected is None:
        require(actual is None and expected is None,f"Missing-value mismatch for {field}.")
    else:
        require(isclose(float(actual),float(expected),rel_tol=1e-9,abs_tol=1e-8),
                f"{field}: API {actual}, independent {expected}.")


def interval(values,games):
    unique,index = np.unique(games,return_inverse=True)
    if len(unique)<2:
        return None,None
    center = float(np.mean(values))
    residual = np.bincount(index,weights=values)-np.bincount(index)*center
    width = 1.95996398454*sqrt(float(residual@residual)*len(unique)/(len(unique)-1))/len(values)
    return center-width,center+width


def metrics(rows,comparison=False):
    if not rows:
        return dict(players=0,maeSeconds=None,overRate=None,underRate=None,exactRate=None)
    field = "cpred" if comparison else "pred"
    errors = [r[field]-r["actual"] for r in rows]
    values = np.asarray(errors,dtype=float)
    games = [r["game_id"] for r in rows]
    low,high = interval(values,games)
    lo_mae,hi_mae = interval(np.abs(values),games)
    greater = [e for e in errors if e>0]
    lower = [-e for e in errors if e<0]
    result = dict(players=len(rows),games=len(set(games)),uniquePlayers=len({r["player_id"] for r in rows}),
        maeSeconds=float(np.abs(values).mean()),biasSeconds=float(values.mean()),
        rmseSeconds=float(np.sqrt(np.mean(values**2))),overRate=len(greater)/len(rows),
        underRate=len(lower)/len(rows),exactRate=sum(e==0 for e in errors)/len(rows),
        overMeanSeconds=float(np.mean(greater)) if greater else None,
        underMeanSeconds=float(np.mean(lower)) if lower else None,
        meanPredictionSeconds=float(np.mean([r[field] for r in rows])),
        meanActualSeconds=float(np.mean([r["actual"] for r in rows])),
        fallbackPlayers=sum(r["cfall"] if comparison else r["fallback"] for r in rows))
    if not comparison:
        result.update(low95BiasSeconds=low,high95BiasSeconds=high,
            low95MaeSeconds=max(0,lo_mae) if lo_mae is not None else None,high95MaeSeconds=hi_mae)
    return result


def accepts(row,f):
    for key,col in (("season","season"),("teamId","team_id")):
        if f.get(key,0) and row[col]!=f[key]:
            return False
    for low,high,col,scale,cap in (
        ("minMeanMinutes","maxMeanMinutes","past_avg_seconds",60,48),
        ("minH1Minutes","maxH1Minutes","h1",60,24),
        ("minAbsMargin","maxAbsMargin","absolute_margin",1,200)):
        value = row[col]
        if low in f and (value is None or value<Decimal(str(f[low]))*scale):
            return False
        if high in f and (value is None or
            (value>=Decimal(str(f[high]))*scale if high=="maxMeanMinutes" and f[high]!=cap else value>Decimal(str(f[high]))*scale)):
            return False
    if row["past_count"]<f.get("minHistory",0):
        return False
    for key,col,yes in (("depth","depth_first","first"),("starter","starter","yes")):
        if f.get(key,"all")!="all":
            wanted = None if f[key]=="unknown" else f[key]==yes
            if row[col] is not wanted:
                return False
    if f.get("predictionSource")=="model" and row["fallback"]:
        return False
    if f.get("predictionSource")=="fallback" and not row["fallback"]:
        return False
    return True


def verify(conn,api,run):
    catalog = dict(conn.execute("SELECT key,source_id FROM ml.h2_usage_sources WHERE run_id=%s",(run,)).fetchall())
    core = catalog["r13/catboost/core/tuned"]
    base = dict(sourceId=core,stage="allocated",window=0,grouping="minutes",widthMinutes=8)
    cases = [
        {},dict(stage="raw"),dict(window=5,widthMinutes=4),dict(window=10,widthMinutes=6),
        dict(window=20,widthMinutes=12),dict(grouping="rank"),dict(grouping="topk"),
        dict(minMeanMinutes=32,maxMeanMinutes=48),dict(minH1Minutes=0,maxH1Minutes=0),
        dict(minAbsMargin=1,maxAbsMargin=5,depth="first",minHistory=5),
        dict(predictionSource="fallback"),dict(season=2025),
        dict(compareSourceId=catalog["r13/catboost/wide/tuned"]),
        dict(sourceId=catalog["r09/catboost/q4"],stage="raw",compareSourceId=core),
        dict(sourceId=catalog["r12/catboost/full"],compareSourceId=core),
        dict(sourceId=catalog["r11/b2/reference"],compareSourceId=core),
    ]
    checked = 0
    for changes in cases:
        f = dict(base,**changes)
        with conn.cursor(row_factory=dict_row) as cur:
            cur.execute("""
                SELECT r.*,w.past_avg_seconds,w.usage_rank,w.past_count,f.raw,f.allocated,f.fallback,
                       c.raw AS craw,c.allocated AS calloc,c.fallback AS cfall
                FROM ml.h2_usage_rows r JOIN ml.h2_usage_windows w
                  ON (w.run_id,w.row_id)=(r.run_id,r.row_id) AND w.history_window=%s
                JOIN ml.h2_usage_forecasts f ON (f.run_id,f.row_id)=(r.run_id,r.row_id) AND f.source_id=%s
                LEFT JOIN ml.h2_usage_forecasts c ON (c.run_id,c.row_id)=(r.run_id,r.row_id) AND c.source_id=%s
                WHERE r.run_id=%s
                """,(f["window"],f["sourceId"],f.get("compareSourceId",0),run))
            rows = cur.fetchall()
        eligible,available,matched = [],[],[]
        for row in rows:
            row["absolute_margin"] = abs(row["margin"]) if row["margin"] is not None else None
            if not accepts(row,f):
                continue
            eligible.append(row)
            row["pred"] = row["raw"] if f["stage"]=="raw" else row["allocated"]
            row["cpred"] = row["craw"] if f["stage"]=="raw" else row["calloc"]
            if row["pred"] is None:
                continue
            available.append(row)
            if f.get("compareSourceId") and row["cpred"] is None:
                continue
            matched.append(row)
        groups = {}
        max_rank = max((r["usage_rank"] or 0 for r in matched),default=0)
        for row in matched:
            if row["past_avg_seconds"] is None:
                keys = ["unknown"]
            elif f["grouping"]=="minutes":
                n = min(int(row["past_avg_seconds"]//(f["widthMinutes"]*60)),ceil(48/f["widthMinutes"])-1)
                keys = ["m"+str(n)]
            elif f["grouping"]=="rank":
                keys = ["r"+str(row["usage_rank"])]
            else:
                keys = ["t"+str(k) for k in range(row["usage_rank"],max_rank+1)]
            for key in keys:
                groups.setdefault(key,[]).append(row)
        url = api.rstrip("/")+f"/api/models/h2-minutes/usage/{run}/metrics?"+urlencode(f)
        with urlopen(url,timeout=120) as response:
            observed = json.load(response)
        require(observed["coverage"]==dict(candidatePlayers=len(eligible),availablePlayers=len(available),matchedPlayers=len(matched)),
                "Filter or common-player coverage mismatch.")
        require({g["key"] for g in observed["groups"]}==set(groups),"Unexpected metric buckets.")
        checks = [("__summary",observed["summary"],matched)]+[(g["key"],g,groups[g["key"]]) for g in observed["groups"]]
        for key,actual,subset in checks:
            for field,value in metrics(subset).items():
                same(actual[field],value,f"{key}/{field}")
            if f.get("compareSourceId") and subset:
                for field,value in metrics(subset,comparison=True).items():
                    same(actual["comparison"][field],value,f"{key}/comparison/{field}")
                gains = np.asarray([abs(r["cpred"]-r["actual"])-abs(r["pred"]-r["actual"]) for r in subset],dtype=float)
                low,high = interval(gains,[r["game_id"] for r in subset])
                for field,value in dict(gainSeconds=float(gains.mean()),low95GainSeconds=low,high95GainSeconds=high).items():
                    same(actual[field],value,f"{key}/{field}")
            checked += 1
        print("Live group/filter case passed",f,flush=True)
    return dict(runId=str(run),filterCases=len(cases),checkedMetricGroups=checked,
                method="Independent exact-error signs, Python filter/group replay and paired game-clustered intervals")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run",required=True,type=uuid.UUID)
    parser.add_argument("--api",default="http://127.0.0.1:5316")
    parser.add_argument("--proof",type=Path)
    args = parser.parse_args()
    with psycopg.connect() as conn:
        conn.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY")
        result = verify(conn,args.api,args.run)
    if args.proof:
        args.proof.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")
    print(result)

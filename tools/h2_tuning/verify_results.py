"""Independently replay daily choices and published R13 errors from durable forecasts."""
import argparse
from dataclasses import dataclass
from decimal import Decimal
import json
from math import isclose
from pathlib import Path
import uuid
import zlib

import numpy as np
import psycopg


MODELS = ("ridge", "random_forest", "catboost", "ebm")
SETS = ("core", "selected", "wide")
SCALE, CAP, BUDGET = 10**28, 1440, 7200
RECORD = np.dtype([("game", "<i8"), ("team", "<i8"), ("player", "<i8"), ("prediction", "<f8")])


def require(ok, message):
    if not ok:
        raise ValueError(message)


def fixed(value):
    n,d = Decimal(str(value)).as_integer_ratio()
    q,r = divmod(n*SCALE,d)
    return q + (2*r > d or (2*r == d and q % 2 == 1))


def allocate(values, players):
    """Independent active-set solution of the bounded least-squares allocation."""
    free, output, budget = list(range(len(values))), [0]*len(values), BUDGET
    while free:
        count = len(free)
        shift = sum(values[i] for i in free) - budget*SCALE
        shares = {i: count*values[i]-shift for i in free}
        denominator = count*SCALE
        lower = {i for i,v in shares.items() if v < 0}
        upper = {i for i,v in shares.items() if v > CAP*denominator}
        require(not (lower and upper), "Projection input exceeds the player bounds.")
        if not lower and not upper:
            pieces = []
            for i,value in shares.items():
                output[i], remainder = divmod(value,denominator)
                pieces.append((-remainder,players[i],i))
            for _,_,i in sorted(pieces)[:BUDGET-sum(output)]:
                output[i] += 1
            break
        for i in upper:
            output[i] = CAP
        budget -= CAP*len(upper)
        free = [i for i in free if i not in lower and i not in upper]
    require(sum(output) == BUDGET and all(0 <= v <= CAP for v in output), "Invalid team allocation.")
    return output


@dataclass
class Forecast:
    raw: np.ndarray
    allocated: np.ndarray
    missing: np.ndarray


def raw_forecast(conn, run, identity, rows, index):
    output, seen = np.full(len(rows),np.nan), np.zeros(len(rows),dtype=bool)
    model,features,preset = identity
    for season,day,count,payload in conn.execute("""
        SELECT season,day::text,player_count,forecast_payload FROM ml.h2_tuning_days
        WHERE run_id=%s AND model=%s AND feature_set=%s AND preset=%s
        """, (run,model,features,preset)):
        packet = np.frombuffer(zlib.decompress(payload),dtype=RECORD)
        require(len(packet) == count, "Forecast packet length mismatch.")
        for g,t,p,pred in packet.tolist():
            i = index[g,t,p]
            require(not seen[i] and rows[i][3:5] == (day,season), "Forecast date or identity mismatch.")
            output[i],seen[i] = pred,True
    require(seen.all() and not np.isinf(output).any(), f"Missing candidate rows: {identity}.")
    return output


def project(raw, rows, teams):
    missing = np.isnan(raw)
    require(np.all((raw[~missing] >= 0) & (raw[~missing] <= CAP)), "Invalid raw forecast.")
    b2 = [r[7] for r in rows]
    values = [fixed(b2[i] if missing[i] else raw[i]) for i in range(len(rows))]
    output = np.empty(len(rows),dtype=np.int16)
    for members in teams:
        output[members] = allocate([values[i] for i in members],[rows[i][2] for i in members])
    return Forecast(np.where(missing,np.asarray(b2,dtype=float),raw),output,missing)


def replay(candidates, eligible, default, rows, policy):
    """Choose using exclusive prefix losses, then append the selected day."""
    order = list(candidates)
    dates = np.asarray([r[3] for r in rows])
    target = np.asarray([r[6] for r in rows])
    raw, allocated, missing = np.empty(len(rows)),np.empty(len(rows),dtype=np.int16),np.empty(len(rows),dtype=bool)
    timeline, last_season = {}, None
    for day in sorted(set(dates)):
        today = np.flatnonzero(dates == day)
        year = rows[today[0]][4]
        if year != last_season:
            history = {k:0 for k in order}
            n,days,last_day,last_season = 0,0,None,year
        supported = days >= policy["minimumValidationDays"] and n >= policy["minimumValidationPlayerGames"]
        key = min(order,key=lambda k:history[k]) if supported else default
        timeline[day] = dict(selected=key,priorDays=days,priorPlayers=n,lastObservedDay=last_day,
            reason="best_prior_mae" if supported else "default_insufficient_history",
            scores=[dict(id=k,mae=history[k]/n if n else None,players=n) for k in order])
        chosen = candidates[key]
        raw[today],allocated[today],missing[today] = chosen.raw[today],chosen.allocated[today],chosen.missing[today]
        observed = today[eligible[today]]
        if len(observed):
            for k,p in candidates.items():
                history[k] += int(np.abs(p.allocated[observed].astype(int)-target[observed]).sum())
            n,days,last_day = n+len(observed),days+1,day
    return Forecast(raw,allocated,missing),timeline


def same(actual, expected, key):
    if actual is None or expected is None:
        require(actual is None and expected is None, f"Missing-value mismatch: {key}.")
    else:
        require(isclose(actual,expected,rel_tol=1e-9,abs_tol=1e-8), f"Metric mismatch {key}: {actual}/{expected}.")


def mean(values):
    return float(np.mean(values)) if len(values) else None


def interval(values, games):
    keys,index = np.unique(games,return_inverse=True)
    if len(keys) < 2:
        return None,None
    center = mean(values)
    residuals = np.bincount(index,weights=values) - np.bincount(index)*center
    width = 1.95996398454*np.sqrt(np.sum(residuals**2)*len(keys)/(len(keys)-1))/len(values)
    return center-width,center+width


def check_metrics(value, prediction, baseline, targets, game_ids, b2_allocated, mask):
    target = targets[mask]
    games = game_ids[mask]
    e = prediction.allocated[mask].astype(float)-target
    raw = prediction.raw[mask]-target
    b2 = np.abs(b2_allocated[mask]-target)
    default = np.abs(baseline.allocated[mask].astype(float)-target)-np.abs(e)
    gain = b2-np.abs(e)
    low,high = interval(gain,games)
    dl,dh = interval(default,games)
    expected = dict(players=len(e),games=len(np.unique(games)),rawMae=mean(np.abs(raw)),allocatedMae=mean(np.abs(e)),
        rmse=float(np.sqrt(np.mean(e**2))) if len(e) else None,bias=mean(e),b2Mae=mean(b2),
        fallbackPlayers=int(prediction.missing[mask].sum()),gainVsB2=mean(gain),
        low95VsB2=low,high95VsB2=high,gainVsDefault=mean(default),low95VsDefault=dl,high95VsDefault=dh)
    for k,v in expected.items():
        same(value[k],v,k)


def verify(conn, run):
    source,settings = conn.execute("SELECT source_allocation_id,settings FROM ml.h2_tuning_runs WHERE id=%s", (run,)).fetchone()
    rows = conn.execute("""SELECT game_id,team_id,player_id,day::text,season,player_group,actual,raw->>'b2',
        (allocated->>'b2')::int FROM ml.h2_allocation_rows WHERE report_id=%s AND reference_team
        ORDER BY game_id,team_id,player_id""",(source,)).fetchall()
    index = {(r[0],r[1],r[2]):i for i,r in enumerate(rows)}
    grouped = {}
    for i,r in enumerate(rows):
        grouped.setdefault(r[:2],[]).append(i)
    teams = list(grouped.values())
    forecasts = {}
    for model in MODELS:
        for features in SETS:
            for preset in settings["presetOrder"]:
                key = model,features,preset
                forecasts[key] = project(raw_forecast(conn,run,key,rows,index),rows,teams)
        print(f"{model}: 9 adayın dağıtımı doğrulandı.",flush=True)
    support = {}
    for features in SETS:
        available = np.logical_and.reduce([~p.missing for (m,f,_),p in forecasts.items() if f == features])
        mask = np.zeros(len(rows),dtype=bool)
        for members in teams:
            mask[members] = available[members].all()
        support[features] = mask
    common = np.logical_and.reduce(list(support.values()))
    all_rows = np.ones(len(rows),dtype=bool)
    timelines = {}
    tuned = {}
    for model in MODELS:
        for features in SETS:
            key = model+"/"+features
            options = {p:forecasts[model,features,p] for p in settings["presetOrder"]}
            tuned[model,features],timelines[key] = replay(options,support[features],"default",rows,settings["selectionPolicy"])
    adaptive = {}
    for model in MODELS:
        options = {model+"/"+f:tuned[model,f] for f in SETS}
        adaptive[model],timelines[model+"/adaptive"] = replay(options,all_rows,model+"/core",rows,settings["selectionPolicy"])
    options = {m+"/"+f:tuned[m,f] for m in MODELS for f in SETS}
    global_prediction,timelines["global"] = replay(options,all_rows,"ridge/core",rows,settings["selectionPolicy"])
    choices = conn.execute("SELECT day::text,choice_key,selection FROM ml.h2_tuning_selections WHERE run_id=%s",(run,)).fetchall()
    require(len(choices) == len(timelines)*len(timelines["global"]), "Dated selector count mismatch.")
    for day,key,record in choices:
        expected = timelines[key][day]
        if key.endswith("/adaptive") or key == "global":
            m,f = expected["selected"].split("/")
            preset = timelines[m+"/"+f][day]["selected"]
        else:
            m,f = key.split("/")
            preset = expected["selected"]
        require(record["model"] == m and record["featureSet"] == f and record["preset"] == preset,
                f"Past-only selected configuration mismatch: {day}/{key}.")
        for field in ("priorDays","priorPlayers","lastObservedDay","reason","scores"):
            require(record[field] == expected[field], f"Past-only validation evidence mismatch: {day}/{key}/{field}.")
        require(record["parameters"] == settings["presets"][m][preset], "Selected parameters changed.")
    seasons,roles = (np.asarray([r[i] for r in rows]) for i in (4,5))
    targets,game_ids,b2_allocated = (np.asarray([r[i] for r in rows]) for i in (6,0,8))
    checks = 0
    for report,kind,model,features,preset in conn.execute("""
        SELECT id,kind,model,feature_set,preset FROM ml.h2_published_tuning_reports WHERE run_id=%s""",(run,)):
        for year,role,metrics in conn.execute("SELECT season,player_group,metrics FROM ml.h2_tuning_slices WHERE report_id=%s",(report,)):
            mask = (seasons == year if year else all_rows) & (roles == role if role != "all" else all_rows)
            items = metrics["rows"] + metrics["adaptiveRows"] + ([metrics["global"]] if metrics["global"] else [])
            for row in items:
                m,f,mode = row["model"],row["featureSet"],row["mode"]
                set_mask = support[f] if f in support else common
                base = forecasts[m,"core","default"] if mode == "adaptive" else forecasts["ridge","core","default"] if mode == "global" else forecasts[m,f,"default"]
                pred = global_prediction if mode == "global" else adaptive[m] if mode == "adaptive" else tuned[m,f] if mode == "tuned" else forecasts[m,f,row["preset"]]
                for scope,selected in (("common",mask & common),("setCommon",mask & set_mask),("operational",mask)):
                    check_metrics(row[scope],pred,base,targets,game_ids,b2_allocated,selected)
                    checks += 1
    require(checks > 0, "No published R13 metrics.")
    return dict(runId=str(run),candidatePackets=conn.execute("SELECT count(*) FROM ml.h2_tuning_days WHERE run_id=%s",(run,)).fetchone()[0],
        candidateConfigurations=len(forecasts),eligiblePlayerGames=len(rows),commonPlayerGames=int(common.sum()),
        replayedDateSelections=len(choices),verifiedMetricPopulations=checks,teamAllocations=len(teams)*len(forecasts))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run",required=True,type=uuid.UUID)
    parser.add_argument("--proof",type=Path)
    args = parser.parse_args()
    with psycopg.connect() as conn:
        conn.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY")
        result = verify(conn,args.run)
    if args.proof:
        args.proof.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")
    print(result)

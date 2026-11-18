"""Validate native R14 forecast copies and independently reconstruct sampled archived team outputs."""
import argparse
from collections import defaultdict
from decimal import Decimal
import json
from pathlib import Path
import sys
import uuid
import zlib

import numpy as np
import psycopg

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from h2_tuning.verify_results import allocate, fixed

RECORD = np.dtype([("game","<i8"),("team","<i8"),("player","<i8"),("prediction","<f8")])


def require(ok,message):
    if not ok:
        raise ValueError(message)


def native(conn,run,sources):
    rows_checked = 0
    for sid,study,model,variant,metadata in sources:
        source = metadata["sourceRunId"]
        if study == "R11":
            query = """
                SELECT count(*),count(*) FILTER(WHERE f.raw IS DISTINCT FROM (a.raw->>%s)::numeric
                    OR f.allocated IS DISTINCT FROM (a.allocated->>%s)::int OR f.fallback)
                FROM ml.h2_usage_forecasts f JOIN ml.h2_usage_rows r
                    ON (r.run_id,r.row_id)=(f.run_id,f.row_id)
                JOIN ml.h2_allocation_rows a ON a.report_id=%s
                    AND (a.game_id,a.team_id,a.player_id)=(r.game_id,r.team_id,r.player_id)
                WHERE f.run_id=%s AND f.source_id=%s
                """
            params = model,model,source,run,sid
        elif study in ("R04","R05","R06","R07","R08","R09"):
            query = """
                SELECT count(*),count(*) FILTER(WHERE f.raw IS DISTINCT FROM (a.predictions->>%s)::numeric
                    OR f.allocated IS NOT NULL OR f.fallback)
                FROM ml.h2_usage_forecasts f JOIN ml.h2_usage_rows r
                    ON (r.run_id,r.row_id)=(f.run_id,f.row_id)
                JOIN ml.h2_comparison_rows a ON a.run_id=%s AND a.step=%s AND a.model=%s
                    AND (a.game_id,a.team_id,a.player_id)=(r.game_id,r.team_id,r.player_id)
                WHERE f.run_id=%s AND f.source_id=%s
                """
            params = variant,source,study,model,run,sid
        else:
            continue
        count,mismatches = conn.execute(query,params).fetchone()
        require(count == 110942 and mismatches == 0,f"Native archive mismatch: {study}/{model}/{variant}.")
        rows_checked += count
    return rows_checked


def packets(conn,source,dates):
    sid,study,model,variant,metadata = source
    lineage = metadata["sourceRunId"]
    kind = metadata["kind"]
    if study == "R12":
        query = """SELECT forecast_payload FROM ml.h2_ablation_days
                   WHERE run_id=%s AND model=%s AND variant=%s AND day::text=ANY(%s)"""
        params = lineage,model,variant,dates
    elif kind == "candidate":
        features,preset = variant.split("/")
        query = """SELECT forecast_payload FROM ml.h2_tuning_days
                   WHERE run_id=%s AND model=%s AND feature_set=%s AND preset=%s AND day::text=ANY(%s)"""
        params = lineage,model,features,preset,dates
    else:
        choice = "global" if kind == "global" else model+"/adaptive" if kind == "adaptive" else model+"/"+metadata["featureSet"]
        query = """
            SELECT d.forecast_payload FROM ml.h2_tuning_selections s JOIN ml.h2_tuning_days d
              ON d.run_id=s.run_id AND d.day=s.day AND d.model=s.selection->>'model'
              AND d.feature_set=s.selection->>'featureSet' AND d.preset=s.selection->>'preset'
            WHERE s.run_id=%s AND s.choice_key=%s AND s.day::text=ANY(%s)
            """
        params = lineage,choice,dates
    result = {}
    for payload, in conn.execute(query,params):
        values = np.frombuffer(zlib.decompress(payload),dtype=RECORD)
        for g,t,p,v in values.tolist():
            require((g,t,p) not in result,"Duplicate sampled archive forecast.")
            result[g,t,p] = v
    return result


def verify(conn,run):
    sources = conn.execute("""SELECT source_id,study,model,variant,metadata
                             FROM ml.h2_usage_sources WHERE run_id=%s ORDER BY source_id""",(run,)).fetchall()
    require(len(sources) == 276,"Incomplete source catalog.")
    counts = conn.execute("""SELECT source_id,count(*) FROM ml.h2_usage_forecasts WHERE run_id=%s GROUP BY source_id""",(run,)).fetchall()
    require(len(counts) == len(sources) and all(n == 110942 for _,n in counts),"Missing source player-games.")
    native_count = native(conn,run,sources)
    dates = conn.execute("""SELECT season,day::text FROM ml.h2_usage_rows WHERE run_id=%s
                           GROUP BY season,day ORDER BY season,day""",(run,)).fetchall()
    by_year = defaultdict(list)
    for year,day in dates:
        by_year[year].append(day)
    sampled_dates = [day for year in sorted(by_year)
                     for day in (by_year[year][0],by_year[year][len(by_year[year])//2])]
    examples = conn.execute("""SELECT row_id,game_id,team_id,player_id,day::text
                              FROM ml.h2_usage_rows WHERE run_id=%s AND day::text=ANY(%s)
                              ORDER BY game_id,team_id,player_id""",(run,sampled_dates)).fetchall()
    row_ids = [r[0] for r in examples]
    teams = defaultdict(list)
    for r in examples:
        teams[r[1:3]].append(r)
    ref_id = conn.execute("SELECT metadata->>'sourceRunId' FROM ml.h2_usage_sources WHERE run_id=%s AND study='R11' LIMIT 1",(run,)).fetchone()[0]
    references = {tuple(r[:3]):r[3] for r in conn.execute("""SELECT game_id,team_id,player_id,raw->>'b2'
        FROM ml.h2_allocation_rows WHERE report_id=%s""",(ref_id,))}
    checked,team_count = 0,0
    for source in sources:
        sid,study,model,variant,metadata = source
        if study not in ("R12","R13"):
            continue
        raw = packets(conn,source,sampled_dates)
        copied = {r[0]:r[1:] for r in conn.execute("""SELECT row_id,raw,allocated,fallback
            FROM ml.h2_usage_forecasts WHERE run_id=%s AND source_id=%s AND row_id=ANY(%s)""",(run,sid,row_ids))}
        require(len(copied) == len(examples),"Sampled usage forecast absent.")
        for members in teams.values():
            values,missing = {},{}
            for row_id,g,t,p,_ in members:
                value = raw[g,t,p]
                missing[p] = bool(np.isnan(value))
                values[p] = references[g,t,p] if missing[p] else str(float(value))
            allocated = allocate([fixed(values[p]) for _,_,_,p,_ in members],[p for _,_,_,p,_ in members])
            for row,projected in zip(members,allocated,strict=True):
                rid,g,t,p,_ = row
                require(copied[rid] == (Decimal(values[p]),projected,missing[p]),
                        f"Archived team replay mismatch: {study}/{model}/{variant}/{g}/{p}.")
                checked += 1
            team_count += 1
        print(f"{study}/{model}/{variant}: sampled teams match.",flush=True)
    budgets = conn.execute("""
        SELECT count(*) FROM (
            SELECT f.source_id,r.game_id,r.team_id
            FROM ml.h2_usage_forecasts f JOIN ml.h2_usage_rows r
              ON (r.run_id,r.row_id)=(f.run_id,f.row_id)
            WHERE f.run_id=%s
            GROUP BY f.source_id,r.game_id,r.team_id
            HAVING count(f.allocated)>0 AND
              (count(f.allocated)<>count(*) OR sum(f.allocated)<>7200)) invalid
        """,(run,)).fetchone()[0]
    require(budgets == 0,"Invalid archived team budgets.")
    return dict(runId=str(run),sources=len(sources),forecastRows=sum(n for _,n in counts),
        nativeRowsCompared=native_count,decodedSamplePlayerGames=checked,
        independentlyAllocatedSampleTeams=team_count,sampledDates=sampled_dates,
        invalidTeamBudgets=budgets)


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

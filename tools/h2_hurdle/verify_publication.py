"""Independently verify persisted R14 outputs, scenarios and live API arithmetic.

This verifier reads the publication tables directly and does not call the
publication's projection, scenario summary or metric implementations.
"""
import argparse
from decimal import Decimal
import json
from math import floor,isclose
from pathlib import Path
import sys
from urllib.parse import urlencode
from urllib.request import urlopen
import uuid
import zlib

import numpy as np
import psycopg
from psycopg.rows import dict_row

sys.path.insert(0,str(Path(__file__).resolve().parents[1]/"h2_usage"))
from verify_metrics import accepts,interval,metrics,same


def require(ok,message):
    if not ok:
        raise ValueError(message)


def quantile(sorted_values,q):
    position=(len(sorted_values)-1)*q
    a=floor(position)
    b=min(a+1,len(sorted_values)-1)
    return sorted_values[a]+(sorted_values[b]-sorted_values[a])*(position-a)


def aux(rows):
    available=[r for r in rows if r["probability"] is not None]
    condition=[r for r in rows if r["conditional_mean"] is not None and r["actual"]>0]
    intervals=[r for r in rows if r["p10_seconds"] is not None and r["p90_seconds"] is not None]
    def average(values):
        return float(np.mean(values)) if values else None
    losses=[]
    for row in available:
        p=np.clip(row["probability"],1e-12,1-1e-12)
        losses.append(-np.log(p if row["actual"]>0 else 1-p))
    expected=[r for r in rows if r["expected_seconds"] is not None]
    medians=[r for r in rows if r["median_seconds"] is not None]
    return dict(players=len(available),playedPlayers=sum(r["actual"]>0 for r in available),
        brierScore=average([(r["probability"]-(r["actual"]>0))**2 for r in available]),
        logLoss=average(losses),conditionalPlayers=len(condition),
        conditionalMaeSeconds=average([abs(r["conditional_mean"]-r["actual"]) for r in condition]),
        intervalPlayers=len(intervals),intervalCoverage=average([r["p10_seconds"]<=r["actual"]<=r["p90_seconds"] for r in intervals]),
        meanIntervalWidthSeconds=average([r["p90_seconds"]-r["p10_seconds"] for r in intervals]),
        expectedPlayers=len(expected),expectedMaeSeconds=average([abs(r["expected_seconds"]-r["actual"]) for r in expected]),
        medianPlayers=len(medians),medianMaeSeconds=average([abs(r["median_seconds"]-r["actual"]) for r in medians]))


def verify_tables(conn,run):
    state=conn.execute("SELECT status,source_usage_id FROM ml.h2_hurdle_runs WHERE id=%s",(run,)).fetchone()
    require(state and state[0]=="completed","Publication has not completed")
    usage=state[1]
    methods=conn.execute("SELECT source_id,model,method_id FROM ml.h2_hurdle_methods WHERE run_id=%s ORDER BY source_id",(run,)).fetchall()
    require(len(methods)==40,"Expected four families and ten methods")
    counts=conn.execute("SELECT model,method_id,count(*) FROM ml.h2_hurdle_rows WHERE run_id=%s GROUP BY model,method_id",(run,)).fetchall()
    require(len(counts)==40 and all(n==110942 for _,_,n in counts),"Unequal source player coverage")
    invalid=conn.execute("""SELECT count(*) FROM (
      SELECT f.model,f.method_id,r.game_id,r.team_id,sum(f.allocated) AS total
      FROM ml.h2_hurdle_rows f JOIN ml.h2_usage_rows r ON r.run_id=f.source_usage_id AND r.row_id=f.row_id
      WHERE f.run_id=%s GROUP BY f.model,f.method_id,r.game_id,r.team_id) t WHERE total<>7200""",(run,)).fetchone()[0]
    require(invalid==0,"Point forecasts violate the team budget")
    invalid=conn.execute("""SELECT count(*) FROM ml.h2_hurdle_rows n
      JOIN ml.h2_usage_sources s ON s.run_id=n.source_usage_id AND s.key='r13/'||n.model||'/core/tuned'
      JOIN ml.h2_usage_forecasts f ON f.run_id=s.run_id AND f.source_id=s.source_id AND f.row_id=n.row_id
      WHERE n.run_id=%s AND n.method_id='single_core' AND
       (n.raw IS DISTINCT FROM f.raw OR n.allocated IS DISTINCT FROM f.allocated OR n.fallback IS DISTINCT FROM f.fallback)
      """,(run,)).fetchone()[0]
    require(invalid==0,"Reference changed the sealed R13 outputs")
    invalid=conn.execute("""SELECT count(*) FROM ml.h2_hurdle_rows WHERE run_id=%s AND method_id LIKE 'hurdle_%%'
      AND ((expected_seconds IS NOT NULL AND (probability IS NULL OR conditional_mean IS NULL))
        OR (probability IS NOT NULL AND conditional_mean IS NOT NULL AND
          (expected_seconds IS NULL OR abs(expected_seconds-probability*conditional_mean)>1e-9))
        OR (NOT fallback AND (expected_seconds IS NULL OR abs(raw::float8-expected_seconds)>1e-9)))""",(run,)).fetchone()[0]
    require(invalid==0,"Raw hurdle point is not its probability times conditional mean")
    invalid=conn.execute("""SELECT count(*) FROM ml.h2_hurdle_rows WHERE run_id=%s AND
      ((method_id IN('single_core','single_role','group_corrected') AND
        (probability IS NOT NULL OR conditional_mean IS NOT NULL OR expected_seconds IS NOT NULL)) OR
       (scenario_supported AND probability=0 AND allocated<>0))""",(run,)).fetchone()[0]
    require(invalid==0,"Unsupported model auxiliaries or never-active player minutes were manufactured")
    rows=conn.execute("SELECT day,document FROM ml.h2_hurdle_calibration WHERE run_id=%s",(run,)).fetchall()
    require(len(rows)==40*579,"Daily calibration ledger is incomplete")
    for day,doc in rows:
        for key in ("trainLastDay","positiveTrainLastDay","calibrationLastDay"):
            require(doc.get(key) is None or doc[key]<str(day),f"Current/future date in {key}")
    require(conn.execute("SELECT count(*) FROM ml.h2_published_hurdle_reports WHERE run_id=%s",(run,)).fetchone()[0]==41,
        "Missing main or child Reports publication")
    return usage,methods,dict(forecastRows=sum(n for _,_,n in counts),methods=40,dailyLedgers=len(rows),
        referencePlayers=4*110942,pointTeamBudgets=40*8712,reports=41)


def verify_scenarios(conn,run):
    total_teams,total_draws,total_players=0,0,0
    for model in ("ridge","random_forest","catboost","ebm"):
        for method in ("joint_core","joint_role"):
            stored={}
            for game,team,player,*values in conn.execute("""SELECT r.game_id,r.team_id,r.player_id,
                f.probability,f.conditional_mean,f.expected_seconds,f.median_seconds,f.p10_seconds,f.p90_seconds,
                f.raw,f.scenario_count FROM ml.h2_hurdle_rows f JOIN ml.h2_usage_rows r
                ON r.run_id=f.source_usage_id AND r.row_id=f.row_id
                WHERE f.run_id=%s AND f.model=%s AND f.method_id=%s AND f.scenario_supported""",(run,model,method)):
                stored[(game,team,player)]=values
            seen=set()
            with conn.transaction(),conn.cursor(name=f"scenarios_{model}_{method}") as cur:
                cur.itersize=64
                cur.execute("""SELECT game_id,team_id,player_ids,scenario_count,payload,metadata
                  FROM ml.h2_hurdle_scenarios WHERE run_id=%s AND model=%s AND method_id=%s
                  ORDER BY game_id,team_id""",(run,model,method))
                for game,team,players,count,payload,note in cur:
                    require(len(set(players))==len(players),"Duplicate scenario player identity")
                    matrix=np.frombuffer(zlib.decompress(payload),dtype="<u2").reshape(count,len(players))
                    require(count==256 and (matrix.sum(axis=1)==7200).all() and (matrix<=1440).all()
                        and ((matrix>0).sum(axis=1)>=5).all(),"Invalid joint team realization")
                    sorted_values=np.sort(matrix.astype(float),axis=0)
                    sums=matrix.sum(axis=0).astype(float)
                    positive=(matrix>0).sum(axis=0)
                    mean=sums/count
                    require(float(mean.sum())==7200,"Marginal expectations lost the team budget")
                    p10,median,p90=[quantile(sorted_values,q) for q in (.1,.5,.9)]
                    for i,player in enumerate(players):
                        key=(game,team,player)
                        require(key in stored and key not in seen,"Scenario candidate mismatch")
                        p,mu,e,m,lo,hi,raw,n=stored[key]
                        require(n==count and p==positive[i]/count and e==mean[i] and float(raw)==mean[i],"Scenario p or mean mismatch")
                        if positive[i]:
                            same(mu,sums[i]/positive[i],"joint conditional mean")
                        else:
                            require(mu is None,"Never-active player received conditional mean")
                        same(m,median[i],"joint median");same(lo,p10[i],"joint P10");same(hi,p90[i],"joint P90")
                        seen.add(key)
                    total_teams+=1;total_draws+=count;total_players+=len(players)
            require(seen==stored.keys(),"A supported player has no archived joint scenario")
    return dict(scenarioTeams=total_teams,teamDraws=total_draws,scenarioPlayerRows=total_players)


def verify_api(conn,api,run,methods):
    def fetch(path,params=None):
        with urlopen(api.rstrip("/")+path+("?"+urlencode(params) if params else ""),timeout=90) as response:
            return json.load(response,parse_float=Decimal)
    catalogue={(model,method):source for source,model,method in methods}
    cases=[dict(sourceId=catalogue[(model,method)],compareSourceId=catalogue[(model,"single_core")])
        for model,method in (("catboost","single_role"),("ridge","group_corrected"),
        ("random_forest","hurdle_role_probability"),("ebm","hurdle_role_duration"),("catboost","joint_role"))]
    cases += [dict(cases[-1],maxH1Minutes=0),dict(cases[-1],season=2025,grouping="rank"),
        dict(cases[-1],grouping="topk",minMeanMinutes=32,maxMeanMinutes=48),
        dict(cases[-1],stage="raw",window=5,widthMinutes=4,minAbsMargin=10),
        dict(cases[-1],predictionSource="fallback"),dict(cases[2],maxH1Minutes=0,window=20)]
    checked=0
    for changes in cases:
        f=dict(stage="allocated",window=0,grouping="minutes",widthMinutes=8)
        f.update(changes)
        with conn.cursor(row_factory=dict_row) as cur:
            cur.execute("""SELECT r.*,w.past_count,w.past_avg_seconds,w.usage_rank,
                f.raw,f.allocated,f.fallback,f.probability,f.conditional_mean,f.expected_seconds,f.median_seconds,
                f.p10_seconds,f.p90_seconds,c.raw AS craw,c.allocated AS calloc,c.fallback AS cfall
              FROM ml.h2_hurdle_rows f JOIN ml.h2_hurdle_methods m
                ON (m.run_id,m.model,m.method_id)=(f.run_id,f.model,f.method_id) AND m.source_id=%s
              JOIN ml.h2_usage_rows r ON (r.run_id,r.row_id)=(f.source_usage_id,f.row_id)
              JOIN ml.h2_usage_windows w ON (w.run_id,w.row_id)=(r.run_id,r.row_id) AND w.history_window=%s
              JOIN ml.h2_hurdle_methods cm ON cm.run_id=f.run_id AND cm.source_id=%s
              JOIN ml.h2_hurdle_rows c ON (c.run_id,c.model,c.method_id,c.row_id)=(cm.run_id,cm.model,cm.method_id,f.row_id)
              WHERE f.run_id=%s""",(f["sourceId"],f["window"],f["compareSourceId"],run))
            source=cur.fetchall()
        rows=[]
        for r in source:
            r["absolute_margin"]=abs(r["margin"]) if r["margin"] is not None else None
            if accepts(r,f):
                r["pred"]=r["raw"] if f["stage"]=="raw" else Decimal(r["allocated"])
                r["cpred"]=r["craw"] if f["stage"]=="raw" else Decimal(r["calloc"])
                rows.append(r)
        data=fetch(f"/api/models/h2-minutes/hurdles/{run}/metrics",f)
        for k,v in metrics(rows).items():same(data["summary"].get(k),v,k);checked+=1
        for k,v in metrics(rows,True).items():same(data["summary"]["comparison"].get(k),v,"comparison/"+k);checked+=1
        if rows:
            gain=[float(abs(r["cpred"]-r["actual"])-abs(r["pred"]-r["actual"])) for r in rows]
            lo,hi=interval(gain,[r["game_id"] for r in rows])
            for k,v in dict(gainSeconds=np.mean(gain),low95GainSeconds=lo,high95GainSeconds=hi).items():
                same(data["summary"].get(k),v,k);checked+=1
        for k,v in aux(rows).items():same((data.get("auxiliary") or {}).get(k),v,k);checked+=1
        groups={}
        maximum=max((r["usage_rank"] or 0 for r in rows),default=0)
        for r in rows:
            if r["past_avg_seconds"] is None:keys=["unknown"]
            elif f["grouping"]=="minutes":keys=["m"+str(min(int(r["past_avg_seconds"]//(60*f["widthMinutes"])),int(np.ceil(48/f["widthMinutes"]))-1))]
            elif f["grouping"]=="rank":keys=["r"+str(r["usage_rank"])]
            else:keys=["t"+str(k) for k in range(r["usage_rank"],maximum+1)]
            for key in keys:groups.setdefault(key,[]).append(r)
        require(set(groups)=={g["key"] for g in data["groups"]},"API group membership mismatch")
        for group in data["groups"]:
            for k,v in metrics(groups[group["key"]]).items():same(group.get(k),v,"group/"+k);checked+=1
            for k,v in aux(groups[group["key"]]).items():same(group["auxiliary"].get(k),v,"groupaux/"+k);checked+=1
    return dict(apiCases=len(cases),independentMetricComparisons=checked)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run-id",required=True,type=uuid.UUID)
    parser.add_argument("--api",default="http://127.0.0.1:5317")
    parser.add_argument("--proof",type=Path,required=True)
    args=parser.parse_args()
    with psycopg.connect(autocommit=True) as conn:
        usage,methods,proof=verify_tables(conn,args.run_id)
        proof.update(verify_scenarios(conn,args.run_id))
        proof.update(verify_api(conn,args.api,args.run_id,methods))
    proof.update(runId=str(args.run_id),sourceUsageId=str(usage),passed=True)
    args.proof.write_text(json.dumps(proof,indent=2,ensure_ascii=False)+"\n")
    print(json.dumps(proof,ensure_ascii=False))


if __name__=="__main__":main()

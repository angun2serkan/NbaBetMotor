"""Independently inspect frozen inputs, historical role facts and archived daily probabilities."""
import argparse
from hashlib import sha256
import json
from pathlib import Path

import numpy as np
import pandas as pd
import psycopg

from checkpoint import unpack


def require(ok,message):
    if not ok:
        raise ValueError(message)


def verify(conn,root,run_id,require_complete=True):
    settings,total,done = conn.execute("SELECT settings,total_units,completed_units FROM ml.h2_hurdle_runs WHERE id=%s",(run_id,)).fetchone()
    roles,frames,expected,known_total = {},{},set(),0
    for year in (2023,2024,2025,2026):
        source,features = root/"inputs"/f"{year}.pkl",root/"features"/f"{year}.pkl"
        require(sha256(source.read_bytes()).hexdigest()==settings["inputSha256"][str(year)]["source"],"Pinned source changed.")
        require(sha256(features.read_bytes()).hexdigest()==settings["inputSha256"][str(year)]["features"],"Frozen features changed.")
        original,frame = pd.read_pickle(source),pd.read_pickle(features)
        base = settings["featureColumns"]["core_margin"]
        preserved = base+["gameDate","gameId","teamSeasonId","playerId","seasonEndYear","isScored","actualH2Seconds"]
        pd.testing.assert_frame_equal(original[preserved],frame[preserved])
        frames[year] = frame
        known_total += int(frame.usageUnknown.eq(1).sum())
        for row in frame.loc[frame.isScored].itertuples(index=False):
            roles[row.gameId,row.teamSeasonId,row.playerId] = row
        for day in frame.loc[frame.isScored,"gameDate"].unique():
            expected.update((year,model,variant,day) for model in ("ridge","random_forest","catboost","ebm") for variant in settings["variants"])
    facts = conn.execute("""SELECT r.game_id,r.team_id,r.player_id,w.past_count,w.past_avg_seconds,w.usage_rank,w.last_observed_day::text
        FROM ml.h2_usage_rows r JOIN ml.h2_usage_windows w USING(run_id,row_id)
        WHERE r.run_id=%s AND w.history_window=0""",(settings["sources"]["usageReportId"],)).fetchall()
    require(len(facts)==len(roles),"Role source row coverage differs.")
    by_roster = {}
    for game,team,player,count,average,rank,last in facts:
        row = roles[game,team,player]
        require(row.usagePastCount==count,"Prior count differs from R14 archive.")
        require((average is None and np.isnan(row.usagePastMean)) or
                (average is not None and abs(float(average)-row.usagePastMean)<1e-8),"Prior mean differs from R14 archive.")
        require(row.usageRank==(0 if rank is None else rank/16),"Competition rank differs.")
        require(row.usageUnknown==int(count==0),"Missing role is not preserved.")
        require(row.usageSupport==count/20,"Historical support differs.")
        require(last is None or last<row.gameDate,"Same/future date entered role features.")
        by_roster.setdefault((game,team),[]).append(row)
    for players in by_roster.values():
        total_mean = sum(r.usagePastMean for r in players if r.usagePastCount)
        for row in players:
            share = row.usagePastMean/total_mean if row.usagePastCount and total_mean else 0.
            require(abs(share-row.usageShare)<1e-12,"Current-roster share denominator differs.")
    rows = conn.execute("""SELECT season,model,variant,day::text,training_count,positive_count,player_count,forecast_payload
        FROM ml.h2_hurdle_days WHERE run_id=%s""",(run_id,)).fetchall()
    saved,partial = set(),0
    forecasts,probabilities,positive_means = 0,0,0
    indexes = {y:{day:f for day,f in frame.groupby("gameDate",sort=False)} for y,frame in frames.items()}
    full_columns = settings["featureColumns"]["role_margin"]
    prior = {}
    for year,frame in frames.items():
        valid = np.isfinite(frame[full_columns].to_numpy(dtype=float)).all(axis=1) & np.isfinite(frame.actualH2Seconds)
        count = 0
        positives = 0
        for day,today in frame.groupby("gameDate",sort=True):
            prior[year,day] = count,positives
            selected = valid[today.index]
            count += int(selected.sum())
            positives += int((selected & today.actualH2Seconds.gt(0)).sum())
    for year,model,variant,day,count,positives,players,payload in rows:
        key = year,model,variant,day
        require(key in expected and key not in saved,"Unexpected/duplicate daily packet.")
        saved.add(key)
        require((count,positives)==prior[year,day],"Training count includes ineligible or same-day rows.")
        current = indexes[year][day]
        packet = unpack(payload)
        require(players==len(current)==len(packet),"Packet roster coverage differs.")
        for field,column in (("game","gameId"),("team","teamSeasonId"),("player","playerId")):
            np.testing.assert_array_equal(packet[field],current[column])
        valid = np.isfinite(current[full_columns].to_numpy(dtype=float)).all(axis=1)
        p,mu,point = packet["probability"],packet["positive_mean"],packet["prediction"]
        require(not np.isfinite(point[~valid]).any(),"Incomplete features got learned points.")
        if variant=="single_role":
            require(np.isnan(p).all() and np.isnan(mu).all(),"A single-stage model invented probability or conditional mean.")
            np.testing.assert_array_equal(np.isfinite(point),valid & (count>=30))
        else:
            np.testing.assert_array_equal(np.isfinite(p),valid & (count>=30))
            np.testing.assert_array_equal(np.isfinite(mu),valid & (positives>=30))
            require(np.all((p[np.isfinite(p)]>=0)&(p[np.isfinite(p)]<=1)),"Invalid playing probability.")
            require(np.all((mu[np.isfinite(mu)]>=1)&(mu[np.isfinite(mu)]<=1440)),"Invalid positive duration.")
            np.testing.assert_allclose(point,p*mu,rtol=0,atol=0,equal_nan=True)
            partial += int((np.isfinite(p)&np.isnan(mu)).sum())
        forecasts += int(np.isfinite(point).sum())
        probabilities += int(np.isfinite(p).sum())
        positive_means += int(np.isfinite(mu).sum())
    require(len(saved)==done,"Progress count differs from atomic packet archive.")
    if require_complete:
        require(saved==expected and done==total,"Daily archive is incomplete.")
    return dict(runId=str(run_id),expectedPackets=len(expected),savedPackets=len(saved),scoredRoleRows=len(roles),
        sourceRows=sum(len(f) for f in frames.values()),unknownRoleRows=known_total,priorRoleFactsMatched=len(facts),
        finitePoints=forecasts,finiteProbabilities=probabilities,finiteConditionalMeans=positive_means,
        probabilityOnlyPlayerPackets=partial,method="Independent packet inspection and exact R14 archived prior-role comparison")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    parser.add_argument("--run",required=True)
    parser.add_argument("--output",required=True,type=Path)
    parser.add_argument("--allow-partial",action="store_true")
    args = parser.parse_args()
    with psycopg.connect() as conn:
        conn.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY")
        result = verify(conn,args.workspace,args.run,not args.allow_partial)
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")
    print(json.dumps(result),flush=True)

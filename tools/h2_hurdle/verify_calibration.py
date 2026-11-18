"""Independent chronological replay of R14 correction and uncertainty choices.

This reads only sealed forecast archives and forecast-only candidate intervals.
It does not import the publication correction/calibration/scenario implementation.
"""
import argparse
from collections import defaultdict
import json
from pathlib import Path

import numpy as np
import psycopg
from sklearn.isotonic import IsotonicRegression

from archives import load,require
from h2_allocation.reference import allocate,input_score
from study import MODELS,CORRECTION_WIDTHS,CORRECTION_STRENGTHS,SCALES,JOINT_BASES


def read_method(conn,run,model,method,n):
    values = conn.execute("""SELECT row_id,raw::text,allocated,fallback,probability,conditional_mean
        FROM ml.h2_hurdle_rows WHERE run_id=%s AND model=%s AND method_id=%s ORDER BY row_id""",
        (run,model,method)).fetchall()
    require(len(values)==n,"Missing derived method")
    return dict(raw=np.array([float(v[1]) for v in values]),text=[v[1] for v in values],
        allocated=np.array([v[2] for v in values]),fallback=np.array([v[3] for v in values]),
        probability=np.array([v[4] if v[4] is not None else np.nan for v in values]),
        positive_mean=np.array([v[5] if v[5] is not None else np.nan for v in values]))


def correction(conn,run,frame,source,model):
    original=read_method(conn,run,model,'single_role',len(frame))
    corrected=read_method(conn,run,model,'group_corrected',len(frame))
    notes=dict(conn.execute("""SELECT day::text,document->'correction' FROM ml.h2_hurdle_calibration
        WHERE run_id=%s AND model=%s AND method_id='group_corrected'""",(run,model)))
    keys=['none']+[f'{w}/{s}' for w in CORRECTION_WIDTHS for s in CORRECTION_STRENGTHS]
    checked=0
    for year,season in frame.groupby('seasonEndYear'):
        past={w:defaultdict(list) for w in CORRECTION_WIDTHS}
        loss=dict.fromkeys(keys,0.)
        seen,learned,dates,last=0,0,0,None
        for day,today in season.groupby('gameDate',sort=True):
            note=notes[day]
            expected=min(keys,key=loss.get) if dates>=5 and learned>=100 else 'none'
            require(note['selected']==expected and note['players']==seen and note['directPlayers']==learned and
                    note['days']==dates and note['lastObservedDay']==last,'Correction choice used wrong prior evidence')
            for item in note['scores']:
                require(item['mae'] is None if seen==0 else abs(item['mae']-loss[item['id']]/seen)<1e-9,
                        'Correction prior MAE differs')
            ids=today.index.to_numpy(); raw=original['raw'][ids]; missing=original['fallback'][ids]
            mean=today.usagePastMean.to_numpy();actual=today.actualH2Seconds.to_numpy()
            groups={w:np.where(np.isfinite(mean),np.minimum(np.floor(np.nan_to_num(mean)/(60*w)),np.ceil(48/w)-1),-1).astype(int)
                    for w in CORRECTION_WIDTHS}
            candidates={'none':raw.copy()}
            for width in CORRECTION_WIDTHS:
                delta=np.zeros(len(ids))
                for group in np.unique(groups[width]):
                    old=past[width][int(group)]
                    shift=float(np.median(old))*len(old)/(len(old)+50) if len(old)>=30 else 0.
                    archived=note['groups'][str(width)][str(group)]
                    require(archived['players']==len(old) and abs(archived['correctionSeconds']-shift)<1e-9,
                            'Correction group support or shift differs')
                    delta[groups[width]==group]=shift
                delta[missing]=0
                for strength in CORRECTION_STRENGTHS:
                    candidates[f'{width}/{strength}']=np.clip(raw+strength*delta,0,1440)
            raw_expected=candidates[expected]
            require(np.allclose(corrected['raw'][ids],raw_expected,atol=1e-9,rtol=0),'Selected correction raw differs')
            allocated={}
            teams=list(today.reset_index(drop=True).groupby(['gameId','teamSeasonId'],sort=False).indices.values())
            players=today.playerId.to_numpy()
            for key,candidate in candidates.items():
                points=np.empty(len(ids),dtype=int)
                for team in teams:
                    scores={int(players[i]):source['b2_exact'][ids[i]] if missing[i] else input_score(str(float(candidate[i]))) for i in team}
                    prediction=allocate(scores)
                    points[team]=[prediction[int(players[i])] for i in team]
                allocated[key]=points
            require(np.array_equal(corrected['allocated'][ids],allocated[expected]),'Selected correction point differs')
            # Label append happens after checking the current before-date selection.
            direct=~missing
            for width in CORRECTION_WIDTHS:
                for group in np.unique(groups[width][direct]):
                    selected=direct&(groups[width]==group)
                    past[width][int(group)].extend((actual[selected]-raw[selected]).tolist())
            if direct.any():
                for key,prediction in allocated.items():loss[key]+=float(np.abs(prediction-actual).sum())
                seen+=len(ids);learned+=int(direct.sum());dates+=1;last=day
            checked+=len(ids)
    return dict(playerGames=checked,days=len(notes),pastOnlyChoices=True,postAllocationSelectionReplayed=True)


def uncertainty(conn,run,frame,model,method,base):
    raw=read_method(conn,run,model,base,len(frame))
    notes=dict(conn.execute("""SELECT day::text,document->'joint' FROM ml.h2_hurdle_calibration
        WHERE run_id=%s AND model=%s AND method_id=%s""",(run,model,method)))
    by_day=defaultdict(list)
    lookup={(int(r.gameId),int(r.teamSeasonId),int(r.playerId)):(str(r.gameDate),int(r.actualH2Seconds))
            for r in frame.itertuples()}
    count=0
    with conn.transaction(),conn.cursor(name='calibration_candidates') as cursor:
        cursor.itersize=128
        cursor.execute("""SELECT game_id,team_id,player_ids,metadata FROM ml.h2_hurdle_scenarios
            WHERE run_id=%s AND model=%s AND method_id=%s""",(run,model,method))
        for game,team,players,metadata in cursor:
            day=lookup[game,team,players[0]][0]
            actual=np.array([lookup[game,team,p][1] for p in players])
            intervals=metadata['candidateIntervals']
            require([v['scale'] for v in intervals]==list(SCALES),'Candidate scales changed')
            scores=[]
            for interval in intervals:
                low,high=np.array(interval['p10']),np.array(interval['p90'])
                require(len(low)==len(players) and (low<=high).all(),'Invalid forecast-only candidate interval')
                scores.append(float((high-low+10*np.maximum(low-actual,0)+10*np.maximum(actual-high,0)).sum()))
            by_day[day].append((len(players),np.array(scores)))
            count+=1
    for year,season in frame.groupby('seasonEndYear'):
        px,py=[],[];scores=np.zeros(len(SCALES));n,dates=0,0;last=None
        for day,today in season.groupby('gameDate',sort=True):
            note=notes[day];pnote=note['probability'];snote=note['scale']
            require(pnote['players']==len(py) and pnote['positivePlayers']==sum(py),
                    'Probability calibration used wrong prior sample')
            calibrated=len(py)>=100 and min(sum(py),len(py)-sum(py))>=10
            require(pnote['calibrated']==calibrated,'Probability support differs')
            if calibrated:
                fitted=IsotonicRegression(y_min=0,y_max=1,out_of_bounds='clip').fit(px,py)
                np.testing.assert_allclose(pnote['thresholdsX'],fitted.X_thresholds_,atol=1e-15,rtol=0)
                np.testing.assert_allclose(pnote['thresholdsY'],fitted.y_thresholds_,atol=1e-15,rtol=0)
            selected=int(np.argmin(scores)) if dates>=5 and n>=100 else 0
            require(snote['selectedScale']==SCALES[selected] and snote['players']==n and snote['days']==dates and
                    snote['lastObservedDay']==last,'Scale selection differs from prior interval score')
            for j,item in enumerate(snote['scores']):
                require(item['meanScore'] is None if n==0 else abs(item['meanScore']-scores[j]/n)<1e-8,
                        'Prior interval score differs')
            # All present-day outcomes enter after before-date evidence checks.
            ids=today.index.to_numpy();valid=np.isfinite(raw['probability'][ids])
            px.extend(raw['probability'][ids][valid].tolist());py.extend((today.actualH2Seconds.to_numpy()[valid]>0).astype(int).tolist())
            if by_day[day]:
                n+=sum(item[0] for item in by_day[day]);scores+=sum((item[1] for item in by_day[day]),start=np.zeros(len(SCALES)))
                dates+=1;last=day
    return dict(days=len(notes),scenarioTeams=count,isotonicPastOnlyReplayed=True,intervalScorePastOnlyReplayed=True)


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--workspace',type=Path,required=True)
    parser.add_argument('--run-id',required=True)
    parser.add_argument('--proof',type=Path,required=True)
    args=parser.parse_args()
    proof=dict(id=args.run_id,models={})
    with psycopg.connect(autocommit=True) as conn:
        frame,source=load(conn,args.workspace,args.run_id)
        for model in MODELS:
            proof['models'][model]=dict(correction=correction(conn,args.run_id,frame,source,model),
                uncertainty={method:uncertainty(conn,args.run_id,frame,model,method,base) for method,base in JOINT_BASES.items()})
            print('Calibration replay verified',model,flush=True)
    args.proof.write_text(json.dumps(proof,indent=2,ensure_ascii=False)+'\n')


if __name__=='__main__':main()

"""Counterfactual prefix test of real frozen four-family R14 forecasts.

No database mutation. Current/future H2 values are set to zero while original
component forecasts remain frozen; predictions and joint draws through the
perturbation date must remain byte-for-byte identical.
"""
import argparse
from hashlib import sha256
import json
from pathlib import Path

import numpy as np
import psycopg

import publish
from archives import load,core_reference,packets
from study import MODELS


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--workspace',type=Path,required=True)
    parser.add_argument('--run-id',required=True)
    parser.add_argument('--proof',type=Path,required=True)
    args=parser.parse_args()
    proof=dict(id=args.run_id,scope='publication/calibration; original fitted component packets are frozen',models={})
    with psycopg.connect(autocommit=True) as conn:
        frame,source=load(conn,args.workspace,args.run_id)
        days=sorted(frame.gameDate.unique())[:12];cutoff=days[8]
        mask=frame.gameDate.isin(days).to_numpy();small=frame[mask].reset_index(drop=True)
        subset=dict(source)
        for key in ('b2','b2_allocated'):subset[key]=source[key][mask]
        for key in ('b2_exact','b2_text'):subset[key]=[v for v,yes in zip(source[key],mask) if yes]
        for model in MODELS:
            original=core_reference(conn,source['usage'],model,len(frame))
            original={k:v[mask] if isinstance(v,np.ndarray) else [z for z,yes in zip(v,mask) if yes] for k,v in original.items()}
            component=packets(conn,args.run_id,model,frame)
            component={k:{field:v[mask].copy() for field,v in value.items()} for k,value in component.items()}
            publish.core_reference=lambda *args:original
            publish.packets=lambda *args:component
            def replay(current):
                evidence={}
                def checkpoint(conn,run,usage,model,day,members,values,notes,scenarios,existing=None):
                    digest=sha256()
                    for key,v in sorted(values.items()):
                        digest.update(key.encode());digest.update(v['allocated'][members].tobytes())
                        for field in ('raw','probability','positive_mean','expected','median','p10','p90'):
                            digest.update(v[field][members].tobytes())
                    for method,game,team,ids,draws,meta in scenarios:
                        digest.update(f'{method}/{game}/{team}'.encode());digest.update(draws.tobytes())
                    evidence[day]=digest.hexdigest()
                publish.save_day=checkpoint
                publish.derive_model(None,args.run_id,args.workspace,current,subset,model)
                return evidence
            before=replay(small)
            changed=small.copy();changed.loc[changed.gameDate>=cutoff,'actualH2Seconds']=0
            after=replay(changed)
            for day in days[:9]:
                if before[day]!=after[day]:raise AssertionError(f'Future outcomes changed {model}/{day}')
            proof['models'][model]=dict(playerGames=len(small),cutoff=cutoff,verifiedDates=days[:9],
                originalForecastHashes={day:before[day] for day in days[:9]},futurePerturbationInvariant=True)
            print('Prefix perturbation verified',model,flush=True)
    args.proof.write_text(json.dumps(proof,indent=2,ensure_ascii=False)+'\n')


if __name__=='__main__':main()

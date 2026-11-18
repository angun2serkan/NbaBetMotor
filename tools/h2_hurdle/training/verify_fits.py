"""Fresh independent estimator fits for all four learners, seasons and six variants."""
import argparse
import json
import os
from pathlib import Path

for name in ("OPENBLAS_NUM_THREADS","OMP_NUM_THREADS","MKL_NUM_THREADS","VECLIB_MAXIMUM_THREADS"):
    os.environ[name] = "1"

import numpy as np
import pandas as pd
import psycopg

from checkpoint import unpack


def estimator(model,options,fixed,classification,columns):
    if model=="ridge":
        if classification:
            from sklearn.linear_model import LogisticRegression
            from sklearn.pipeline import make_pipeline
            from sklearn.preprocessing import StandardScaler
            return make_pipeline(StandardScaler(),LogisticRegression(C=1/options["alpha"],max_iter=500,solver="lbfgs",random_state=42))
        from sklearn.linear_model import Ridge
        return Ridge(**options,fit_intercept=True,solver="cholesky")
    if model=="random_forest":
        from sklearn.ensemble import RandomForestClassifier,RandomForestRegressor
        cls = RandomForestClassifier if classification else RandomForestRegressor
        return cls(**options,**fixed,n_jobs=1,random_state=42)
    if model=="catboost":
        from catboost import CatBoostClassifier,CatBoostRegressor
        cls = CatBoostClassifier if classification else CatBoostRegressor
        return cls(**options,border_count=32,loss_function="Logloss" if classification else "RMSE",
                   random_seed=42,thread_count=1,allow_writing_files=False,verbose=False)
    from interpret.glassbox import ExplainableBoostingClassifier,ExplainableBoostingRegressor
    cls = ExplainableBoostingClassifier if classification else ExplainableBoostingRegressor
    return cls(**options,**fixed,n_jobs=1,random_state=42,feature_types=["continuous"]*columns)


def refit(model,options,fixed,x,y,current,classification=False,positive=False):
    if np.ptp(y)==0 or not np.any(np.ptp(x,axis=0)):
        result = np.full(len(current),np.mean(y))
    else:
        learner = estimator(model,options,fixed,classification,x.shape[1])
        learner.fit(x,y)
        if classification:
            result = learner.predict_proba(current)[:,list(learner.classes_).index(1)]
        else:
            result = learner.predict(current)
    return result if classification else np.clip(result,1 if positive else 0,1440)


def verify(conn,root,run_id):
    settings,total,done = conn.execute("SELECT settings,total_units,completed_units FROM ml.h2_hurdle_runs WHERE id=%s",(run_id,)).fetchone()
    if total!=done:
        raise ValueError("Complete training packets are required for the final independent refit audit.")
    results = []
    full = settings["featureColumns"]["role_margin"]
    for year in (2023,2024,2025,2026):
        frame = pd.read_pickle(root/"features"/f"{year}.pkl")
        choices = json.loads((root/"features"/f"{year}-choices.json").read_text())
        complete = np.isfinite(frame[full].to_numpy(dtype=float)).all(axis=1)
        valid = complete & np.isfinite(frame.actualH2Seconds.to_numpy(dtype=float))
        dates = sorted(frame.loc[frame.isScored,"gameDate"].unique())
        for number,model in enumerate(("ridge","random_forest","catboost","ebm")):
            day = dates[len(dates)//2 + (number*13+year)%max(1,len(dates)//4)]
            past = valid & frame.gameDate.lt(day)
            positive = past & frame.actualH2Seconds.gt(0)
            today = frame.gameDate.eq(day)
            current = frame.loc[today]
            wanted = complete[today]
            if past.sum()<30 or positive.sum()<30 or not wanted.any():
                raise ValueError("Audit date has insufficient prior support.")
            parameters = choices[model][day]["parameters"]
            fixed = settings["fixedRegressionSettings"].get(model,{})
            point = np.full(len(current),np.nan)
            point[wanted] = refit(model,parameters,fixed,
                np.ascontiguousarray(frame.loc[past,full].to_numpy(dtype=float)),frame.loc[past,"actualH2Seconds"].to_numpy(),
                np.ascontiguousarray(current.loc[wanted,full].to_numpy(dtype=float)))
            components = {}
            for key,columns in settings["featureColumns"].items():
                p,mu = np.full(len(current),np.nan),np.full(len(current),np.nan)
                # Production's advanced column selection yields F order. Match reductions,
                # while constructing rows/values independently; see verify_layout.py.
                p[wanted] = refit(model,parameters,fixed,
                    np.asfortranarray(frame.loc[past,columns].to_numpy(dtype=float)),frame.loc[past,"actualH2Seconds"].gt(0).astype(int).to_numpy(),
                    np.asfortranarray(current.loc[wanted,columns].to_numpy(dtype=float)),classification=True)
                mu[wanted] = refit(model,parameters,fixed,
                    np.asfortranarray(frame.loc[positive,columns].to_numpy(dtype=float)),frame.loc[positive,"actualH2Seconds"].to_numpy(),
                    np.asfortranarray(current.loc[wanted,columns].to_numpy(dtype=float)),positive=True)
                components[key] = p,mu
            for variant,spec in settings["variants"].items():
                row = conn.execute("""SELECT training_count,positive_count,player_count,forecast_payload FROM ml.h2_hurdle_days
                    WHERE (run_id,season,model,variant,day)=(%s,%s,%s,%s,%s)""",(run_id,year,model,variant,day)).fetchone()
                if row[:3]!=(int(past.sum()),int(positive.sum()),len(current)):
                    raise ValueError("Independent historical support differs from the saved packet.")
                archived = unpack(row[3])
                for field,column in (("game","gameId"),("team","teamSeasonId"),("player","playerId")):
                    np.testing.assert_array_equal(archived[field],current[column])
                p,mu,prediction = np.full(len(current),np.nan),np.full(len(current),np.nan),point.copy()
                if "probability" in spec:
                    p,mu = components[spec["probability"]][0],components[spec["positive"]][1]
                    prediction = p*mu
                for field,expected in (("prediction",prediction),("probability",p),("positive_mean",mu)):
                    np.testing.assert_allclose(archived[field],expected,rtol=1e-9,atol=2e-6,equal_nan=True)
                results.append(dict(season=year,day=day,model=model,variant=variant,preset=choices[model][day]["preset"],
                    trainingCount=int(past.sum()),positiveCount=int(positive.sum()),players=len(current),
                    maxPointDifferenceSeconds=float(np.nanmax(abs(prediction-archived["prediction"])))))
            print(year,model,"six independently refitted variants match",flush=True)
    return dict(runId=str(run_id),auditDays=16,componentRefits=112,variantComparisons=len(results),
                players=sum(row["players"] for row in results),fits=results)


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    parser.add_argument("--run",required=True)
    parser.add_argument("--output",required=True,type=Path)
    args = parser.parse_args()
    with psycopg.connect() as conn:
        result = verify(conn,args.workspace,args.run)
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")
    print(json.dumps({k:v for k,v in result.items() if k!="fits"}))

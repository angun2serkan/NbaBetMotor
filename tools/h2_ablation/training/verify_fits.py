"""Independent deterministic refits of one chronological date for every R12 learner and variant."""
import argparse
from datetime import date
import json
import os
from pathlib import Path

for name in ("OPENBLAS_NUM_THREADS","OMP_NUM_THREADS","MKL_NUM_THREADS","VECLIB_MAXIMUM_THREADS"):
    os.environ[name] = "1"

import numpy as np
import pandas as pd
import psycopg
from catboost import CatBoostRegressor
from interpret.glassbox import ExplainableBoostingRegressor
from sklearn.ensemble import RandomForestRegressor
from sklearn.linear_model import Ridge
from checkpoint import unpack


def refit(name, x, y, future, settings):
    options = settings["parameters"][name].copy()
    options.update(settings["fixedParameters"].get(name,{}))
    seed = settings["seed"]
    if y.min() == y.max() or np.all(x.min(axis=0)==x.max(axis=0)):
        return np.full(len(future),y.mean())
    if name == "ridge":
        estimator = Ridge(**options,fit_intercept=True,solver="cholesky")
    elif name == "random_forest":
        estimator = RandomForestRegressor(**options,n_jobs=1,random_state=seed)
    elif name == "catboost":
        estimator = CatBoostRegressor(**options,random_seed=seed,thread_count=1,allow_writing_files=False,verbose=False)
    else:
        estimator = ExplainableBoostingRegressor(**options,n_jobs=1,feature_types=["continuous"]*x.shape[1],random_state=seed)
    estimator.fit(x,y)
    return np.clip(estimator.predict(future),0,1440)


def verify(conn, root, run_id):
    settings, total, done = conn.execute("""SELECT settings,total_units,completed_units FROM ml.h2_ablation_runs
        WHERE id=%s""",(run_id,)).fetchone()
    if total != done:
        raise ValueError("Tamamlanmış tahmin arşivi gerekli.")
    # Rotate seasons, dates and roles deterministically; samples are fixed independently of observed errors.
    frames = {year: pd.read_pickle(root / "inputs" / f"{year}.pkl") for year in range(2023,2027)}
    models = sorted(settings["parameters"])
    variants = sorted(settings["featureColumns"])
    cases = []
    for k,name in enumerate(models):
        for j,variant in enumerate(variants):
            year = 2023+(k+j)%4
            f = frames[year]
            matrix = settings["featureColumns"][variant]
            historical = (f[settings["featureColumns"]["full"]].notna().all(axis=1) & f.actualH2Seconds.notna())
            past_count = historical.groupby(f.gameDate).sum().sort_index().cumsum().shift(1,fill_value=0)
            available = f[matrix].notna().all(axis=1).groupby(f.gameDate).any()
            days = sorted(d for d in f.loc[f.isScored,"gameDate"].unique()
                          if past_count[d]>=settings["minimumTrainingRows"] and available[d])
            day = days[(len(days)//5 + 13*j + 7*k) % len(days)]
            prefix = f.gameDate.lt(day)
            common_train = (prefix & f[settings["featureColumns"]["full"]].notna().all(axis=1)
                            & f.actualH2Seconds.notna())
            test = f.loc[f.gameDate.eq(day)]
            training_count, n, packet = conn.execute("""SELECT training_count,player_count,forecast_payload
                FROM ml.h2_ablation_days WHERE (run_id,season,model,variant,day)=(%s,%s,%s,%s,%s)""",
                (run_id,year,name,variant,day)).fetchone()
            archived = unpack(packet)
            wanted = test[matrix].notna().all(axis=1).to_numpy()
            if (len(archived)!=n or n!=len(test) or training_count!=common_train.sum()
                    or training_count<settings["minimumTrainingRows"] or not wanted.any()):
                raise ValueError(f"Geçmiş veya test kapsamı uyuşmuyor: {year}/{day}/{name}/{variant}.")
            for c1,c2 in (("game","gameId"),("team","teamSeasonId"),("player","playerId")):
                np.testing.assert_array_equal(archived[c1],test[c2])
            expected = np.full(len(test),np.nan)
            x = np.ascontiguousarray(f.loc[common_train,matrix].to_numpy(dtype=float))
            y = f.loc[common_train,"actualH2Seconds"].to_numpy(dtype=float)
            expected[wanted] = refit(name,x,y,test.loc[wanted,matrix].to_numpy(dtype=float),settings)
            np.testing.assert_allclose(archived["prediction"],expected,rtol=1e-9,atol=2e-6,equal_nan=True)
            cases.append(dict(season=year,day=day,model=name,variant=variant,previousTrainingRows=int(training_count),
                              players=n,learned=int(wanted.sum()),maxDifferenceSeconds=float(np.nanmax(abs(expected-archived["prediction"])))))
        print(name,len(cases),"doğrulanmış tarih/sürüm",flush=True)
    return dict(runId=str(run_id),modelCount=len(models),variantCount=len(variants),caseCount=len(cases),
                players=sum(c["players"] for c in cases),fits=cases)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    parser.add_argument("--run",required=True)
    parser.add_argument("--output",required=True,type=Path)
    args = parser.parse_args()
    with psycopg.connect() as conn:
        result = verify(conn,args.workspace,args.run)
    args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")

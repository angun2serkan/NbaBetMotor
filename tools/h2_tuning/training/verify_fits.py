"""Independently refit a sealed chronological date for each R13 learner, set and preset."""
import argparse
import json
import os
from pathlib import Path

for name in ("OPENBLAS_NUM_THREADS", "OMP_NUM_THREADS", "MKL_NUM_THREADS", "VECLIB_MAXIMUM_THREADS"):
    os.environ[name] = "1"

import numpy as np
import pandas as pd
import psycopg
from catboost import CatBoostRegressor
from interpret.glassbox import ExplainableBoostingRegressor
from sklearn.ensemble import RandomForestRegressor
from sklearn.linear_model import Ridge
from checkpoint import unpack


def refit(model, parameters, fixed, seed, x, y, test):
    options = dict(parameters, **fixed)
    if y.min() == y.max() or np.all(x.min(axis=0) == x.max(axis=0)):
        return np.full(len(test),y.mean())
    if model == "ridge":
        estimator = Ridge(**options, fit_intercept=True, solver="cholesky")
    elif model == "random_forest":
        estimator = RandomForestRegressor(**options,n_jobs=1,random_state=seed)
    elif model == "catboost":
        estimator = CatBoostRegressor(**options,random_seed=seed,thread_count=1,
                                      allow_writing_files=False,verbose=False)
    else:
        estimator = ExplainableBoostingRegressor(**options,n_jobs=1,random_state=seed,
                                                feature_types=["continuous"]*x.shape[1])
    estimator.fit(x,y)
    return np.clip(estimator.predict(test),0,1440)


def verify(conn, root, run_id):
    settings,total,done = conn.execute("SELECT settings,total_units,completed_units FROM ml.h2_tuning_runs WHERE id=%s",
                                     (run_id,)).fetchone()
    if total != done:
        raise ValueError("Bütün günlük aday tahminleri gerekli.")
    frames = {year:pd.read_pickle(root / "inputs" / f"{year}.pkl") for year in range(2023,2027)}
    results = []
    for k,model in enumerate(settings["presets"]):
        for j,(feature_set,columns) in enumerate(settings["featureColumns"].items()):
            for n,preset in enumerate(settings["presetOrder"]):
                year = 2023+(k+j+n)%4
                frame = frames[year]
                complete = frame[columns].notna().all(axis=1)
                valid = complete & frame.actualH2Seconds.notna()
                counts = valid.groupby(frame.gameDate).sum().sort_index().cumsum().shift(1,fill_value=0)
                can_predict = complete.groupby(frame.gameDate).any()
                dates = sorted(d for d in frame.loc[frame.isScored,"gameDate"].unique()
                               if counts[d] >= settings["minimumTrainingRows"] and can_predict[d])
                day = dates[(len(dates)//5 + 11*j + 7*k + 13*n) % len(dates)]
                past = valid & frame.gameDate.lt(day)
                current = frame.loc[frame.gameDate.eq(day)]
                wanted = current[columns].notna().all(axis=1).to_numpy()
                count,players,packet = conn.execute("""SELECT training_count,player_count,forecast_payload
                    FROM ml.h2_tuning_days WHERE (run_id,season,model,feature_set,preset,day)=(%s,%s,%s,%s,%s,%s)""",
                    (run_id,year,model,feature_set,preset,day)).fetchone()
                archived = unpack(packet)
                if count != past.sum() or len(archived) != len(current) or players != len(current):
                    raise ValueError("Geçmişe dayalı eğitim kapsamı farklı.")
                for a,b in (("game","gameId"),("team","teamSeasonId"),("player","playerId")):
                    np.testing.assert_array_equal(archived[a],current[b])
                x = np.ascontiguousarray(frame.loc[past,columns].to_numpy(dtype=float))
                y = frame.loc[past,"actualH2Seconds"].to_numpy(dtype=float)
                expected = np.full(len(current),np.nan)
                expected[wanted] = refit(model,settings["presets"][model][preset],settings["fixedParameters"].get(model,{}),
                    settings["seed"],x,y,current.loc[wanted,columns].to_numpy(dtype=float))
                np.testing.assert_allclose(archived["prediction"],expected,rtol=1e-9,atol=2e-6,equal_nan=True)
                results.append(dict(season=year,day=day,model=model,featureSet=feature_set,preset=preset,
                    previousTrainingRows=int(count),players=int(players),learned=int(wanted.sum()),
                    maxDifferenceSeconds=float(np.nanmax(abs(expected-archived["prediction"])))))
        print(model,"tüm girdi ve ayar örnekleri eşleşti",flush=True)
    return dict(runId=str(run_id),modelCount=len(settings["presets"]),
                featureSetCount=len(settings["featureColumns"]),presetCount=len(settings["presetOrder"]),
                caseCount=len(results),players=sum(r["players"] for r in results),fits=results)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    parser.add_argument("--run",required=True)
    parser.add_argument("--output",required=True,type=Path)
    args = parser.parse_args()
    with psycopg.connect() as conn:
        result = verify(conn,args.workspace,args.run)
    args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")

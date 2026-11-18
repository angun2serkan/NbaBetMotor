"""Expand frozen daily constructor settings and strictly prior training-date support."""
import argparse
import json
from pathlib import Path

import numpy as np
import pandas as pd


def export(root):
    manifest = json.loads((root/"manifest.json").read_text())
    columns = manifest["featureColumns"]["role_margin"]
    fixed = manifest["fixedRegressionSettings"]
    records = []
    for year in (2023,2024,2025,2026):
        frame = pd.read_pickle(root/"features"/f"{year}.pkl")
        choice = json.loads((root/"features"/f"{year}-choices.json").read_text())
        valid = np.isfinite(frame[columns].to_numpy(dtype=float)).all(axis=1)&np.isfinite(frame.actualH2Seconds)
        last,positive_last,count,positive_count = None,None,0,0
        for day,today in frame.groupby("gameDate",sort=True):
            if today.isScored.any():
                for model,choices in choice.items():
                    selected = choices[day]
                    options = selected["parameters"]
                    regression = dict(options,**fixed.get(model,{}))
                    common = dict(random_state=42,n_jobs=1)
                    if model=="ridge":
                        regression.update(fit_intercept=True,solver="cholesky")
                        classifier = dict(C=1/options["alpha"],solver="lbfgs",max_iter=500,random_state=42,
                                          preprocessing="StandardScaler fitted on prior training rows")
                    elif model=="catboost":
                        regression.update(random_seed=42,thread_count=1,allow_writing_files=False,verbose=False)
                        classifier = dict(options,border_count=32,loss_function="Logloss",random_seed=42,
                                          thread_count=1,allow_writing_files=False,verbose=False)
                    else:
                        regression.update(common)
                        classifier = dict(regression)
                        if model=="ebm":
                            regression["feature_types"] = classifier["feature_types"] = "all continuous; dimensions from featureColumns"
                    records.append(dict(season=year,model=model,day=day,preset=selected["preset"],
                        trainingCount=count,positiveCount=positive_count,trainLastDay=last,positiveTrainLastDay=positive_last,
                        regressorParameters=regression,classifierParameters=classifier))
            selected = valid[today.index]
            n = int(selected.sum())
            p = int((selected & today.actualH2Seconds.gt(0)).sum())
            if n:
                last = day
                count += n
            if p:
                positive_last = day
                positive_count += p
    result = dict(runId=manifest["id"],sourceTuningId=manifest["sources"]["tuningRunId"],
        featureSets=manifest["featureColumns"],variants=manifest["variants"],
        constantTrainingPolicy="If all target classes or all covariates are constant, use their empirical training mean/frequency.",
        days=records)
    (root/"training-metadata.json").write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")
    return result


if __name__=="__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    args = parser.parse_args()
    result = export(args.workspace)
    print(result["runId"],len(result["days"]),"frozen training records")

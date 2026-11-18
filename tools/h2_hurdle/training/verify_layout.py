"""Explain and bound the independent audit's C/F logistic convergence sensitivity."""
import argparse
from hashlib import sha256
import json
import os
from pathlib import Path

for name in ("OPENBLAS_NUM_THREADS","OMP_NUM_THREADS","MKL_NUM_THREADS","VECLIB_MAXIMUM_THREADS"):
    os.environ[name] = "1"

import numpy as np
import pandas as pd
import psycopg
from sklearn.linear_model import LogisticRegression,Ridge
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

from checkpoint import unpack


def digest(value):
    return sha256(np.ascontiguousarray(value).tobytes()).hexdigest()


def verify(conn,root,run_id):
    settings = conn.execute("SELECT settings FROM ml.h2_hurdle_runs WHERE id=%s",(run_id,)).fetchone()[0]
    frame = pd.read_pickle(root/"features/2023.pkl")
    day = "2023-03-16"
    options = json.loads((root/"features/2023-choices.json").read_text())["ridge"][day]["parameters"]
    full = settings["featureColumns"]["role_margin"]
    complete = np.isfinite(frame[full].to_numpy(dtype=float)).all(axis=1)
    past = complete & frame.actualH2Seconds.notna() & frame.gameDate.lt(day)
    positive = past & frame.actualH2Seconds.gt(0)
    today = frame.loc[frame.gameDate.eq(day)]
    known = np.isfinite(today[full]).all(axis=1)
    target = frame.loc[past,"actualH2Seconds"].gt(0).astype(int).to_numpy()
    positive_target = frame.loc[positive,"actualH2Seconds"].to_numpy()
    results = []
    components = {}
    for name,columns in settings["featureColumns"].items():
        base = frame.loc[past,columns].to_numpy(dtype=float)
        current = np.asfortranarray(today.loc[known,columns].to_numpy(dtype=float))
        classifiers,predictions,means = [],[],[]
        for order in ("C","F"):
            matrix = np.array(base,order=order,copy=True)
            learner = make_pipeline(StandardScaler(),LogisticRegression(C=1/options["alpha"],solver="lbfgs",max_iter=500,random_state=42))
            learner.fit(matrix,target)
            classifiers.append(learner)
            predictions.append(learner.predict_proba(current)[:,1])
            regressor = Ridge(**options,fit_intercept=True,solver="cholesky")
            regressor.fit(np.array(frame.loc[positive,columns].to_numpy(dtype=float),order=order,copy=True),positive_target)
            means.append(np.clip(regressor.predict(current),1,1440))
        c,f = classifiers
        p_c,p_f = predictions
        mu_c,mu_f = means
        components[name] = dict(p_c=p_c,p_f=p_f,mu_c=mu_c,mu_f=mu_f)
        bound = np.abs(mu_f)*np.abs(p_f-p_c)+np.abs(p_c)*np.abs(mu_f-mu_c)
        difference = np.abs(p_f*mu_f-p_c*mu_c)
        if not (difference<=bound+1e-9).all():
            raise ValueError("Independent product arithmetic bound failed.")
        results.append(dict(featureSet=name,rows=len(base),positiveRows=len(positive_target),columns=len(columns),
            logicalMatrixSha256C=digest(np.array(base,order="C")),logicalMatrixSha256F=digest(np.array(base,order="F")),
            identicalFeatureValues=bool(np.array_equal(np.array(base,order="C"),np.array(base,order="F"))),
            targetSha256=digest(target),positiveTargetSha256=digest(positive_target),
            maximumScalerMeanDifference=float(np.max(abs(c["standardscaler"].mean_-f["standardscaler"].mean_))),
            maximumScalerScaleDifference=float(np.max(abs(c["standardscaler"].scale_-f["standardscaler"].scale_))),
            iterationsC=int(c["logisticregression"].n_iter_[0]),iterationsF=int(f["logisticregression"].n_iter_[0]),
            maximumProbabilityDifference=float(np.max(abs(p_f-p_c))),
            maximumConditionalMeanDifferenceSeconds=float(np.max(abs(mu_f-mu_c))),
            maximumPointDifferenceSeconds=float(np.max(difference)),maximumProductBoundSeconds=float(np.max(bound))))
    comparisons = []
    for variant,spec in settings["variants"].items():
        if "probability" not in spec:
            continue
        value = unpack(conn.execute("""SELECT forecast_payload FROM ml.h2_hurdle_days WHERE
            (run_id,season,model,variant,day)=(%s,2023,'ridge',%s,%s)""",(run_id,variant,day)).fetchone()[0])
        p = components[spec["probability"]]["p_f"]
        mu = components[spec["positive"]]["mu_f"]
        for field,expected in (("probability",p),("positive_mean",mu),("prediction",p*mu)):
            np.testing.assert_allclose(value[field][known],expected,rtol=1e-9,atol=2e-6)
        comparisons.append(dict(variant=variant,maximumPointDifferenceSeconds=float(np.max(abs(value["prediction"][known]-p*mu)))))
    return dict(runId=str(run_id),season=2023,day=day,model="ridge",parameters=options,
        trainingCount=int(past.sum()),positiveCount=int(positive.sum()),players=len(today),
        conclusion="Identical logical matrices/targets and constructor parameters. C/F reduction order perturbs StandardScaler roundoff and L-BFGS convergence; F-layout independent fits reproduce frozen packets without relaxing tolerance.",
        absoluteToleranceSeconds=2e-6,relativeTolerance=1e-9,sensitivities=results,archivedFLayoutComparisons=comparisons)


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
    print(json.dumps(result),flush=True)

"""Compatible probability learners; duration settings match the preregistered R13 preset."""
import numpy as np

from design import SEED, FIXED_SETTINGS
from models import predict as regression_predict


def probability_predict(model,options,train_x,train_y,test_x):
    if np.ptp(train_y) == 0 or not np.any(np.ptp(train_x,axis=0)):
        return np.full(len(test_x),float(np.mean(train_y)))
    if model == "ridge":
        from sklearn.linear_model import LogisticRegression
        from sklearn.pipeline import make_pipeline
        from sklearn.preprocessing import StandardScaler
        estimator = make_pipeline(StandardScaler(),LogisticRegression(C=1/options["alpha"],solver="lbfgs",max_iter=500,random_state=SEED))
    elif model == "random_forest":
        from sklearn.ensemble import RandomForestClassifier
        estimator = RandomForestClassifier(**options,**FIXED_SETTINGS[model],n_jobs=1,random_state=SEED)
    elif model == "catboost":
        from catboost import CatBoostClassifier
        estimator = CatBoostClassifier(**options,border_count=32,loss_function="Logloss",random_seed=SEED,
            thread_count=1,allow_writing_files=False,verbose=False)
    else:
        from interpret.glassbox import ExplainableBoostingClassifier
        estimator = ExplainableBoostingClassifier(**options,**FIXED_SETTINGS[model],n_jobs=1,random_state=SEED,
            feature_types=["continuous"]*train_x.shape[1])
    estimator.fit(train_x,train_y)
    result = np.asarray(estimator.predict_proba(test_x))[:,list(estimator.classes_).index(1)]
    if not np.isfinite(result).all() or not ((result>=0)&(result<=1)).all():
        raise ValueError(f"{model}: invalid playing probability.")
    return result


def duration_predict(model,options,train_x,train_y,test_x,positive=False):
    result = regression_predict(model,options,train_x,train_y,test_x)
    # Positive duration targets are integral seconds, so their conditional mean is at least one second.
    return np.maximum(1,result) if positive else result

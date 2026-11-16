"""Fixed, reproducible research estimators. Inputs use the units specified by each study."""
import math

import numpy as np

SEED = 42
MIN_TRAINING_ROWS = 30
DEFAULT_PARAMETERS = {
    "ridge": {"alpha": 1.0},
    "random_forest": {"n_estimators": 12, "max_depth": 6, "min_samples_leaf": 12},
    "catboost": {"iterations": 24, "depth": 4, "learning_rate": 0.15},
    "ebm": {"max_rounds": 32, "max_bins": 32, "interactions": 2, "learning_rate": 0.12},
}
LIMITS = {
    "ridge": {"alpha": (float, 0, math.inf, False)},
    "random_forest": {
        "n_estimators": (int, 1, 256, True), "max_depth": (int, 1, 24, True),
        "min_samples_leaf": (int, 1, 256, True),
    },
    "catboost": {
        "iterations": (int, 1, 512, True), "depth": (int, 1, 10, True),
        "learning_rate": (float, 0, 1, False),
    },
    "ebm": {
        "max_rounds": (int, 1, 1024, True), "max_bins": (int, 4, 256, True),
        "interactions": (int, 0, 10, True), "learning_rate": (float, 0, 1, False),
    },
}
FIXED_SETTINGS = {
    "random_forest": {"max_features": 0.65, "max_samples": 0.35, "bootstrap": True},
    "catboost": {"border_count": 32, "loss_function": "RMSE"},
    "ebm": {"outer_bags": 1, "validation_size": 0, "smoothing_rounds": 0,
            "interaction_smoothing_rounds": 0, "max_interaction_bins": 8, "greedy_ratio": 0},
}


def resolve_parameters(overrides):
    if not isinstance(overrides, dict) or overrides.keys() - DEFAULT_PARAMETERS.keys():
        raise ValueError("Bilinmeyen model ayarı.")
    result = {}
    for name, defaults in DEFAULT_PARAMETERS.items():
        custom = overrides.get(name, {})
        if not isinstance(custom, dict) or custom.keys() - defaults.keys():
            raise ValueError(f"{name}: bilinmeyen parametre.")
        result[name] = {**defaults, **custom}
        for key, value in result[name].items():
            kind, low, high, inclusive = LIMITS[name][key]
            valid_type = type(value) is int if kind is int else type(value) in (int, float)
            if not valid_type or not math.isfinite(value) or value > high or value < low or (not inclusive and value == low):
                raise ValueError(f"{name}.{key}: geçersiz değer.")
    return result


def predict(name, options, train_x, train_y, test_x):
    # When no feature or target varies, least-squares regression is the training mean.
    if np.ptp(train_y) == 0 or not np.any(np.ptp(train_x, axis=0)):
        return np.full(len(test_x), np.mean(train_y))
    if name == "ridge":
        from sklearn.linear_model import Ridge
        estimator = Ridge(**options, fit_intercept=True, solver="cholesky")
    elif name == "random_forest":
        from sklearn.ensemble import RandomForestRegressor
        estimator = RandomForestRegressor(**options, **FIXED_SETTINGS[name], n_jobs=1, random_state=SEED)
    elif name == "catboost":
        from catboost import CatBoostRegressor
        estimator = CatBoostRegressor(**options, **FIXED_SETTINGS[name], random_seed=SEED, thread_count=1,
                                      allow_writing_files=False, verbose=False)
    else:
        from interpret.glassbox import ExplainableBoostingRegressor
        estimator = ExplainableBoostingRegressor(**options, **FIXED_SETTINGS[name], n_jobs=1,
            random_state=SEED, feature_types=["continuous"] * train_x.shape[1])
    estimator.fit(train_x, train_y)
    result = np.asarray(estimator.predict(test_x))
    if not np.isfinite(result).all():
        raise ArithmeticError(f"{name}: sonlu olmayan tahmin üretildi.")
    return np.clip(result, 0, 1440)

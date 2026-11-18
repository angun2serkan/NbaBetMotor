"""Prespecified R14 role and hurdle experiments, inheriting strictly past-selected R13 core settings."""
from pathlib import Path
import sys

TOOLS = Path(__file__).resolve().parents[2]
COMPARISON = TOOLS / "h2_comparison"
sys.path.insert(0,str(COMPARISON))
from features import CARD, CURRENT, ROLE
from r09_features import SCORE, INTERACTIONS
from models import FIXED_SETTINGS, MIN_TRAINING_ROWS, SEED

YEARS = (2023,2024,2025,2026)
MODELS = ("ridge","random_forest","catboost","ebm")
CORE = ROLE + CARD + CURRENT + SCORE + INTERACTIONS
RELATIVE_ROLE = ("usageRank","usageShare","usageSupport","usageUnknown")
FULL = CORE + RELATIVE_ROLE
WITHOUT_MARGIN = tuple(c for c in CORE if c not in SCORE + INTERACTIONS)
FEATURES = {
    "core_margin": CORE,
    "role_margin": FULL,
    "role_no_margin": WITHOUT_MARGIN + RELATIVE_ROLE,
}
VARIANTS = {
    "single_role": dict(point="role_margin"),
    "hurdle_core_both": dict(probability="core_margin",positive="core_margin"),
    "hurdle_role_none": dict(probability="role_no_margin",positive="role_no_margin"),
    "hurdle_role_probability": dict(probability="role_margin",positive="role_no_margin"),
    "hurdle_role_duration": dict(probability="role_no_margin",positive="role_margin"),
    "hurdle_role_both": dict(probability="role_margin",positive="role_margin"),
}
CLASSIFIER_SETTINGS = {
    "ridge": "Past-training StandardScaler then L2 LogisticRegression(C=1/alpha, solver=lbfgs, max_iter=500); all-one-class training uses observed class frequency",
    "random_forest": "RandomForestClassifier with the same trees/depth/leaf/bootstrap/sample settings as the R13 regression preset; unweighted classes",
    "catboost": "CatBoostClassifier with R13 iterations/depth/learning rate, border_count=32 and Logloss; unweighted classes",
    "ebm": "ExplainableBoostingClassifier with R13 rounds/bins/interactions, outer_bags=1, validation_size=0; unweighted classes",
}


def description():
    return dict(featureColumns=FEATURES,variants=VARIANTS,roleColumns=RELATIVE_ROLE,
        minimumTrainingRows=MIN_TRAINING_ROWS,minimumPositiveRows=MIN_TRAINING_ROWS,seed=SEED,
        classifierSettings=CLASSIFIER_SETTINGS,fixedRegressionSettings=FIXED_SETTINGS,
        parameterPolicy="For each model/date use that date's saved R13 core preset, selected using only earlier dates. No new setting search.",
        eligibility="The same finite core-plus-role prior rows are used for every variant; positive models further require prior H2>0.",
        roleDefinition="Same-team/season prior-day roster mean H1+H2. Competition rank/16, mean divided by sum of known roster means, valid count/20, missing-role flag.",
        missingPolicy="Unavailable probability, positive mean and raw point remain NaN separately; no probability or interval is inferred from a B2 point fallback.")

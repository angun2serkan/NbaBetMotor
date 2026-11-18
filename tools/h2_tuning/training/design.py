"""Prespecified R13 feature sets and finite model-capacity candidates."""
from pathlib import Path
import sys

COMPARISON = Path(__file__).resolve().parents[2] / "h2_comparison"
sys.path.insert(0, str(COMPARISON))
from features import CARD, CURRENT, ROLE
from r09_features import INTERACTIONS, SCORE
from models import DEFAULT_PARAMETERS, FIXED_SETTINGS, resolve_parameters

ABLATION = Path(__file__).resolve().parents[2] / "h2_ablation"
# FULL is copied from the frozen R12 definition, preserving exact field order.
FULL = ROLE + CARD + CURRENT
from features import CONTEXT, DELTA, FOUL, RAW, TREND
from r09_features import Q4
FULL += TREND + CONTEXT + ("missingAhead", "isTransfer", "teamAppearances")
FULL += ("h1Delta", "quarterDelta") + FOUL + ("quarterFoulDelta",) + RAW + DELTA + SCORE + INTERACTIONS + Q4

CORE = ROLE + CARD + CURRENT + SCORE + INTERACTIONS
FEATURE_SETS = {"core": CORE, "selected": CORE + ("h1Delta", "quarterDelta"), "wide": FULL}
LABELS = {"core": "Çekirdek", "selected": "Seçilmiş", "wide": "Geniş"}
PRESET_ORDER = ("default", "balanced", "flexible")
PRESETS = {
    "ridge": {
        "default": DEFAULT_PARAMETERS["ridge"],
        "balanced": {"alpha": 10.0},
        "flexible": {"alpha": 0.1},
    },
    "random_forest": {
        "default": DEFAULT_PARAMETERS["random_forest"],
        "balanced": {"n_estimators": 24, "max_depth": 8, "min_samples_leaf": 8},
        "flexible": {"n_estimators": 40, "max_depth": 10, "min_samples_leaf": 6},
    },
    "catboost": {
        "default": DEFAULT_PARAMETERS["catboost"],
        "balanced": {"iterations": 64, "depth": 5, "learning_rate": 0.1},
        "flexible": {"iterations": 128, "depth": 6, "learning_rate": 0.08},
    },
    "ebm": {
        "default": DEFAULT_PARAMETERS["ebm"],
        "balanced": {"max_rounds": 64, "max_bins": 32, "interactions": 2, "learning_rate": 0.12},
        "flexible": {"max_rounds": 96, "max_bins": 64, "interactions": 4, "learning_rate": 0.12},
    },
}
for model, candidates in PRESETS.items():
    for parameters in candidates.values():
        resolve_parameters({model: parameters})

SELECTION_POLICY = {
    "metric": "prior same-season post-allocation MAE on complete learned team rosters",
    "minimumValidationDays": 5,
    "minimumValidationPlayerGames": 100,
    "tieOrder": list(PRESET_ORDER),
    "defaultPreset": "default",
    "defaultFeatureSet": "core",
    "defaultModel": "ridge",
    "featureAndModelSelectionMetric": "prior same-season operational post-allocation MAE including B2",
    "cutoff": "strictly earlier NBA game days; select before adding the target day's outcome",
}


def description():
    return dict(featureColumns=FEATURE_SETS, featureLabels=LABELS, presets=PRESETS,
                fixedParameters=FIXED_SETTINGS, presetOrder=list(PRESET_ORDER), selectionPolicy=SELECTION_POLICY)

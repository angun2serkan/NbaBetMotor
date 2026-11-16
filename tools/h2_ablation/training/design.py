"""R12's predeclared feature groups and paired experiments, using the archived R04–R09 feature units."""
from pathlib import Path
import sys

COMPARISON = Path(__file__).resolve().parents[2] / "h2_comparison"
sys.path.insert(0, str(COMPARISON))
from features import CARD, CONTEXT, CURRENT, DELTA, FAMILIES, FOUL, RAW, ROLE, TREND
from r09_features import INTERACTIONS, Q4, SCORE

GROUPS = {
    "h1": ("Güncel H1 süresi", CURRENT),
    "trend": ("Trend, kadro eksiği ve takım değişikliği", TREND + CONTEXT + ("missingAhead", "isTransfer", "teamAppearances")),
    "quarters": ("Kişisel H1 sapması ve çeyrek süreleri", ("h1Delta", "quarterDelta")),
    "fouls": ("Faul yükü ve çeyreklere dağılımı", FOUL + ("quarterFoulDelta",)),
    "production": ("Ham H1 üretimi", RAW),
    "deviations": ("Kişisel H1 üretim sapmaları", DELTA),
    "margin": ("Devre farkı ve oyuncu rolü", SCORE + INTERACTIONS),
    "q4": ("Geçmiş Q4 kullanımı", Q4),
}

HISTORY = ROLE + CARD
BASE = HISTORY + CURRENT
FULL = HISTORY + tuple(column for _, columns in GROUPS.values() for column in columns)
COMPONENTS = {
    "trend_slope": ("trend", "H1/H2 süre eğimleri ve gözlem sayıları", TREND),
    "trend_absence": ("trend", "Öncelikli takım arkadaşının yokluğu", CONTEXT + ("missingAhead",)),
    "trend_transfer": ("trend", "Transfer ve yeni takım geçmişi", ("isTransfer", "teamAppearances")),
    "quarters_deviation": ("quarters", "Kişisel H1 süre sapması", ("h1Delta",)),
    "quarters_split": ("quarters", "Q2−Q1 süre farkı", ("quarterDelta",)),
    "fouls_burden": ("fouls", "H1 toplam faul düzeyi", FOUL),
    "fouls_split": ("fouls", "Q2−Q1 faul farkı", ("quarterFoulDelta",)),
}
for name, label in (("shooting", "Şut"), ("handling", "Asist ve top kaybı"),
                    ("rebounds", "Ribaund"), ("defense", "Top çalma ve blok")):
    cols = tuple(c for c in RAW + DELTA if c.rsplit("_", 1)[1] in FAMILIES[name])
    COMPONENTS["production_" + name] = ("production", label, cols)


def without(dropped):
    return tuple(col for col in FULL if col not in dropped)


VARIANTS = {"history": HISTORY, "base": BASE, "full": FULL}
PAIRS = {}
for key, (_, columns) in GROUPS.items():
    # A personal production residual encodes observed H1 statistics and an H1-minute exposure.
    # Removing a parent signal also removes representations that could reconstruct it.
    dropped = columns
    if key == "h1":
        dropped += GROUPS["quarters"][1] + DELTA + tuple(c for c in INTERACTIONS if not c.startswith("starter_"))
    if key == "production":
        dropped += DELTA
    before = {"h1": "history", "deviations": "add_production", "q4": "add_margin"}.get(key, "base")
    after = "base" if key == "h1" else "add_" + key
    if key != "h1":
        VARIANTS[after] = VARIANTS[before] + columns
    removed = "drop_" + key
    VARIANTS[removed] = without(dropped)
    PAIRS[key] = {"add": [before, after], "drop": [removed, "full"]}
for key, (_, _, columns) in COMPONENTS.items():
    VARIANTS["drop_" + key] = without(columns)


def description():
    return dict(featureColumns=VARIANTS, pairs=PAIRS,
                groups={k: label for k,(label,_) in GROUPS.items()},
                components={key: dict(groupId=group,label=label,without="drop_"+key,withFull="full")
                            for key,(group,label,_) in COMPONENTS.items()})

"""Historical v1 reference rules and the bounded least-squares team projection."""
from collections import defaultdict, deque
from dataclasses import dataclass
from decimal import Decimal

WINDOW, MIN_GAMES = 10, 5
PRIOR, CAP, BUDGET = 120, 1440, 7200
SCALE = 10**28
DECIMAL_MAX = 2**96 - 1
REFERENCES = ("b0", "b1", "b2")
MODELS = ("ridge", "random_forest", "catboost", "ebm")
METHODS = REFERENCES + MODELS


def round_even(numerator, denominator):
    whole, rest = divmod(numerator, denominator)
    return whole + (2 * rest > denominator or (2 * rest == denominator and whole % 2 == 1))


def decimal_div(numerator, denominator=1):
    """Round fixed-point seconds as System.Decimal (96-bit coefficient, scale <= 28)."""
    places = 1
    while numerator > (DECIMAL_MAX + 1) * places * denominator:
        places *= 10
    result = round_even(numerator, denominator * places)
    if result > DECIMAL_MAX:
        places *= 10
        result = round_even(numerator, denominator * places)
    return result * places


def encode_seconds(raw):
    if raw is None:
        return "null"
    whole, frac = divmod(raw, SCALE)
    return f"{whole}.{frac:028d}".rstrip("0").rstrip(".")


def input_score(text):
    if text is None:
        return None
    value = Decimal(text)
    if not value.is_finite() or not 0 <= value <= CAP:
        raise ValueError("Girdi tahmini [0,1440] aralığında olmalıdır.")
    num, den = value.as_integer_ratio()
    return round_even(num * SCALE, den)


def allocate(scores):
    """Return integral seconds on the capped simplex; a missing member invalidates this method/team."""
    if len(scores) < 5 or any(v is None for v in scores.values()):
        return None
    changes = defaultdict(int)
    cap = CAP * SCALE
    for value in scores.values():
        changes[value] += 1
        changes[value - cap] -= 1
    active, previous, remaining = 0, 0, BUDGET * SCALE
    for point in sorted(changes, reverse=True):
        capacity = active * (previous - point)
        if active and remaining <= capacity:
            shift_numerator = active * previous - remaining
            denominator = active * SCALE
            pieces = {
                player: divmod(min(active * cap, max(0, active * value - shift_numerator)), denominator)
                for player, value in scores.items()
            }
            extra = BUDGET - sum(floor for floor, _ in pieces.values())
            order = sorted(pieces, key=lambda player: (-pieces[player][1], player))
            winners = set(order[:extra])
            return {player: seconds + int(player in winners) for player, (seconds, _) in pieces.items()}
        remaining -= capacity
        active += changes[point]
        previous = point
    raise RuntimeError("Takım dakika tahsisi tamamlanamadı.")


@dataclass(frozen=True)
class Observation:
    season: int
    franchise: int
    starter: bool | None
    actual: int | None


@dataclass(frozen=True)
class Summary:
    franchise: int
    role: bool | None
    count: int
    current: int
    mean: int | None
    positive: bool


class History:
    def __init__(self):
        self.players = defaultdict(lambda: deque(maxlen=WINDOW))

    def before_day(self, season):
        stats, pool = {}, defaultdict(list)
        for player, games in self.players.items():
            recent = [g for g in games if season - 1 <= g.season <= season]
            if not recent:
                continue
            valid = [g for g in recent if g.actual is not None]
            roles = [g.starter for g in recent if g.starter is not None]
            role = sum(roles) * 2 >= len(roles) if roles else None
            mean = decimal_div(sum(g.actual for g in valid) * SCALE, len(valid)) if valid else None
            stat = Summary(recent[-1].franchise, role, len(valid), sum(g.season == season for g in valid),
                           mean, any(g.actual > 0 for g in valid))
            stats[player] = stat
            if role is not None and stat.count >= MIN_GAMES:
                pool[(role, stat.franchise)].append(mean)
                pool[(role, None)].append(mean)
        priors = {}
        for key, values in pool.items():
            if len(values) >= 2:
                total = 0
                for estimate in values:
                    total = decimal_div(total + estimate)
                priors[key] = decimal_div(total, len(values))
        return stats, priors


def baseline(h1, played_h1, starter, old, franchise, priors):
    count = old.count if old else 0
    b0 = None if h1 is None else h1 * SCALE
    source0 = "h1" if h1 is not None else "h1_unavailable"
    if h1 == 0 and starter is not True and (played_h1 or (old and old.positive)):
        b0, source0 = PRIOR * SCALE, "bench_role_prior"
    b1, source1 = b0, "insufficient_history_b0"
    if old and count >= MIN_GAMES:
        b1 = old.mean
        source1 = "history_current" if old.current == count else "history_prior_season" if not old.current else "history_mixed"
    elif old and old.role is not None:
        for peer_team, label in ((franchise, "history_shrunk_team_role"), (None, "history_shrunk_league_role")):
            prior = priors.get((old.role, peer_team))
            if prior is not None:
                personal = decimal_div((old.mean or 0) * count)
                peer = decimal_div(prior * (MIN_GAMES - count))
                b1 = decimal_div(decimal_div(personal + peer), MIN_GAMES)
                source1 = label
                break
    if source1 == "insufficient_history_b0":
        b2, source2 = b0, source1
    elif h1 is None:
        b2, source2 = b1, "missing_h1_b1"
    else:
        b2 = decimal_div(decimal_div(3 * h1 * SCALE, 4) + decimal_div(b1, 4))
        source2 = "blend"
    return (b0, b1, b2), (source0, source1, source2), count

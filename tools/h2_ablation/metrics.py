"""Paired R12 player-game errors after allocating all actual halftime roster candidates."""
from dataclasses import dataclass
from pathlib import Path
import sys

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from h2_allocation.reference import BUDGET, CAP, allocate, input_score
from h2_research.measure import cluster_interval
from study import ROLES, YEARS, comparisons


@dataclass
class Prediction:
    raw: np.ndarray
    allocated: np.ndarray
    fallback: np.ndarray


def projected(learned, frame, teams):
    """Fill missing players with raw B2 and project the entire roster before applying role/season filters."""
    absent = ~np.isfinite(learned)
    if np.isinf(learned).any() or np.any((learned[~absent] < 0) | (learned[~absent] > CAP)):
        raise ValueError("Geçersiz ham R12 tahmini.")
    base, base_exact = frame.b2Raw.to_numpy(), frame.b2Exact.to_numpy()
    players, archived = frame.playerId.to_numpy(), frame.b2Allocated.to_numpy()
    allocated = np.full(len(frame), -1, dtype=np.int16)
    for members in teams:
        if absent[members].all():
            allocated[members] = archived[members]
            continue
        scores = {int(players[i]): base_exact[i] if absent[i] else input_score(str(learned[i])) for i in members}
        result = allocate(scores)
        if result is None:
            raise ValueError("Ortak kadro R11 tahsis kuralını karşılamıyor.")
        allocated[members] = [result[p] for p in players[members]]
    if len(allocated) and np.any((allocated < 0) | (allocated > CAP)):
        raise ValueError("Eksik veya sınır dışında takım dağıtımı.")
    totals = np.bincount(frame.teamIndex, weights=allocated)
    if not np.all(totals == BUDGET):
        raise ValueError("Takım dağıtımı 7.200 saniye ile uyuşmuyor.")
    return Prediction(np.where(absent, base, learned), allocated, absent)


def common_rows(frame, raw_missing):
    with_any_missing = np.bincount(frame.teamIndex, weights=raw_missing.astype(int))
    return with_any_missing[frame.teamIndex] == 0


@dataclass
class Masks:
    index: np.ndarray
    games: int
    teams: int


def select(mask, frame):
    rows = np.flatnonzero(mask)
    return Masks(rows, int(np.unique(frame.gameId.to_numpy()[rows]).size),
                 int(np.unique(frame.teamIndex.to_numpy()[rows]).size))


def population(frame, common):
    scopes = {}
    for year in (0, *YEARS):
        seasons = np.ones(len(frame), dtype=bool) if not year else frame.seasonEndYear.to_numpy() == year
        for role in ROLES:
            mask = seasons if role == "all" else seasons & (frame.group.to_numpy() == role)
            eligible, trained = select(mask, frame), select(mask & common, frame)
            scopes[year, role] = (eligible, trained)
    return scopes


def condition_masks(frame):
    b2 = frame.b2Allocated.to_numpy()
    expected = []
    for n in range(12):
        mask = (b2 >= n * 120) & (b2 < (n + 1) * 120 if n < 11 else b2 <= CAP)
        expected.append(("expected", str(n), f"{2*n}–{2*n+2} dk", mask))
    margin = frame.margin.to_numpy(dtype=float)
    absolute = np.abs(margin)
    bands = [("tie", "Berabere", absolute == 0)]
    for low, high in ((1, 5), (6, 10), (11, 15), (16, 20)):
        bands.append((f"{low}-{high}", f"{low}–{high} sayı fark", (absolute >= low) & (absolute <= high)))
    bands.extend((("21plus", "21+ sayı fark", absolute > 20), ("unknown", "Fark bilinmiyor", ~np.isfinite(absolute))))
    splits = expected + [("margin", key, label, mask) for key, label, mask in bands]
    trend = [
        ("recentTransfer", "Yeni takımda ilk beş kadro maçı", frame.isTransfer.to_numpy(bool) & (frame.teamAppearances.to_numpy() < 5)),
        ("absent", "Öncelikli oyuncu kadroda yok", frame.aheadAbsent.to_numpy(bool)),
    ]
    fouls = frame.h1Fouls.to_numpy(dtype=float)
    # Fixed H1 bands inside a chosen role enable the requested descriptive high-foul comparisons.
    observations = {
        "trend": trend,
        "fouls": [("threePlus", "H1'de 3+ faul", fouls >= 3)],
        "deviations": [("positiveH1", "H1 süresi pozitif", frame.h1Seconds.to_numpy(dtype=float) > 0)],
        "q4": [("history", "Geçmiş Q4 gözlemi var", frame.priorQ4Games.to_numpy() > 0)],
        "margin": [("ahead", "Takım devrede önde", margin > 0), ("behind", "Takım devrede geride", margin < 0)],
    }
    h1 = frame.h1Seconds.to_numpy(dtype=float)
    for low, high in ((0, 480), (480, 960), (960, 1440)):
        span = (h1 >= low) & (h1 < high if high < CAP else h1 <= high)
        for rich, label in ((False, "0–2 faul"), (True, "3+ faul")):
            load = fouls >= 3 if rich else (fouls >= 0) & (fouls < 3)
            observations["fouls"].append((f"h1_{low}_pf_{int(rich)}", f"H1 {low//60}–{high//60} dk · {label}", span & load))
    return {group: splits + [("condition", key, label, mask) for key, label, mask in observations.get(group, [])]
            for group in dict.fromkeys(x['groupId'] for x in comparisons())}


@dataclass
class Errors:
    raw: np.ndarray
    allocated: np.ndarray
    fallback: np.ndarray


class Comparison:
    def __init__(self, before, after, b2_error, games):
        self.before, self.after = before, after
        self.allocated_gain = np.abs(before.allocated) - np.abs(after.allocated)
        self.games = games
        self.b2_error = b2_error

    def details(self, subset):
        i = subset.index
        before, after = self.before.allocated[i], self.after.allocated[i]
        raw_before, raw_after = self.before.raw[i], self.after.raw[i]
        mae_before, mae_after = np.abs(before), np.abs(after)
        lo, hi = cluster_interval(self.allocated_gain[i], self.games[i])
        rms_before = np.sqrt(np.mean(before**2)) if len(i) else None
        rms_after = np.sqrt(np.mean(after**2)) if len(i) else None
        return dict(players=len(i), games=subset.games, teams=subset.teams,
                    rawBeforeMae=mean(np.abs(raw_before)), rawAfterMae=mean(np.abs(raw_after)),
                    rawGain=mean(np.abs(raw_before)-np.abs(raw_after)), allocatedBeforeMae=mean(mae_before),
                    allocatedAfterMae=mean(mae_after), gain=mean(self.allocated_gain[i]), low95=lo, high95=hi,
                    beforeRmse=rms_before, afterRmse=rms_after,
                    rmseGain=float(rms_before-rms_after) if len(i) else None,
                    beforeBias=mean(before), afterBias=mean(after), b2Mae=mean(self.b2_error[i]),
                    gainVsB2=mean(self.b2_error[i] - mae_after), beforeFallbackPlayers=int(self.before.fallback[i].sum()),
                    afterFallbackPlayers=int(self.after.fallback[i].sum()))

    def diagnostic(self, i):
        g = self.games[i]
        gain = self.allocated_gain[i]
        lo, hi = cluster_interval(gain, g)
        return dict(players=len(i), games=int(np.unique(g).size), gain=mean(gain), low95=lo, high95=hi,
                    beforeBias=mean(self.before.allocated[i]), afterBias=mean(self.after.allocated[i]),
                    rawGain=mean(np.abs(self.before.raw[i]) - np.abs(self.after.raw[i])),
                    beforeFallbackPlayers=int(self.before.fallback[i].sum()), afterFallbackPlayers=int(self.after.fallback[i].sum()),
                    bothLearnedPlayers=int((~self.before.fallback[i] & ~self.after.fallback[i]).sum()))


def mean(values):
    return float(values.mean()) if values.size else None


def empty_slices(scopes):
    return {key: dict(eligiblePlayerGames=len(e.index), commonPlayerGames=len(c.index),
                      eligibleGames=e.games, commonGames=c.games, eligibleTeamGames=e.teams,
                      commonTeamGames=c.teams, rows=[], components=[]) for key, (e, c) in scopes.items()}


def append_model(slices, frame, scopes, diagnostics, model, predictions):
    target = frame.actual.to_numpy(dtype=float)
    games = frame.gameId.to_numpy()
    b2_error = np.abs(frame.b2Allocated.to_numpy() - target)
    errors = {v: Errors(p.raw-target, p.allocated-target, p.fallback) for v, p in predictions.items()}
    for pair in comparisons():
        compare = Comparison(errors[pair["beforeVariant"]], errors[pair["afterVariant"]], b2_error, games)
        for key, (eligible, controlled) in scopes.items():
            row = dict(model=model, **pair, common=compare.details(controlled), operational=compare.details(eligible))
            if "componentId" in pair:
                # Component-level transfer/absence and foul contrasts also need a real-use comparison
                # when the control roster has no history (in particular after a team change).
                row["breakdowns"] = split_diagnostics(compare, diagnostics[pair["groupId"]], controlled, eligible,
                                                      conditions_only=True)
                slices[key]["components"].append(row)
                continue
            row["breakdowns"] = split_diagnostics(compare, diagnostics[pair["groupId"]], controlled, eligible)
            slices[key]["rows"].append(row)


def split_diagnostics(compare, splits, controlled, eligible, conditions_only=False):
    ci, ei = controlled.index, eligible.index
    return [dict(kind=kind, id=code, label=label, **compare.diagnostic(ci[mask[ci]]),
                 operational=compare.diagnostic(ei[mask[ei]]))
            for kind, code, label, mask in splits if not conditions_only or kind == "condition"]

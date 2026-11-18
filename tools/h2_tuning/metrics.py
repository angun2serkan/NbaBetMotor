"""R13 same-roster error measures and exact R11 team allocation."""
from dataclasses import dataclass
from pathlib import Path
import sys

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from h2_allocation.reference import allocate, input_score
from h2_research.measure import cluster_interval


@dataclass
class Prediction:
    raw: np.ndarray
    allocated: np.ndarray
    fallback: np.ndarray


def project(raw, frame, teams):
    missing = ~np.isfinite(raw)
    if np.isinf(raw).any() or np.any((raw[~missing] < 0) | (raw[~missing] > 1440)):
        raise ValueError("Geçersiz R13 ham tahmini.")
    players, exact = frame.playerId.to_numpy(), frame.b2Exact.to_numpy()
    allocated = np.empty(len(frame), dtype=np.int16)
    for members in teams:
        if missing[members].all():
            allocated[members] = frame.b2Allocated.to_numpy()[members]
            continue
        values = {int(players[i]): exact[i] if missing[i] else input_score(str(raw[i])) for i in members}
        result = allocate(values)
        if result is None:
            raise ValueError("R13 takım dağıtımı tamamlanamadı.")
        allocated[members] = [result[p] for p in players[members]]
    if not np.all(np.bincount(frame.teamIndex, weights=allocated) == 7200):
        raise ValueError("R13 takım süre bütçesi hatalı.")
    return Prediction(np.where(missing, frame.b2Raw, raw), allocated, missing)


def all_learned(frame, missing):
    teams = np.bincount(frame.teamIndex, weights=missing.astype(int))
    return teams[frame.teamIndex] == 0


def mean(values):
    return float(np.mean(values)) if len(values) else None


def measure(prediction, baseline, frame, mask):
    target = frame.actual.to_numpy(dtype=float)[mask]
    games = frame.gameId.to_numpy()[mask]
    error = prediction.allocated[mask].astype(float) - target
    raw = prediction.raw[mask] - target
    b2_error = np.abs(frame.b2Allocated.to_numpy()[mask] - target)
    gain_b2 = b2_error - np.abs(error)
    gain_default = np.abs(baseline.allocated[mask] - target) - np.abs(error)
    low_b2, high_b2 = cluster_interval(gain_b2, games)
    low_default, high_default = cluster_interval(gain_default, games)
    return dict(players=len(error), games=len(np.unique(games)), teams=len(np.unique(frame.teamIndex.to_numpy()[mask])),
                rawMae=mean(np.abs(raw)), allocatedMae=mean(np.abs(error)), rmse=float(np.sqrt(np.mean(error**2))) if len(error) else None,
                bias=mean(error), b2Mae=mean(b2_error), gainVsB2=mean(gain_b2), low95VsB2=low_b2, high95VsB2=high_b2,
                fallbackPlayers=int(prediction.fallback[mask].sum()), gainVsDefault=mean(gain_default),
                low95VsDefault=low_default, high95VsDefault=high_default)


def concatenate_selection(candidates, day_choices, grid, length):
    raw, allocated, fallback = np.empty(length), np.empty(length, dtype=np.int16), np.empty(length, dtype=bool)
    for day, key in day_choices.items():
        indices, source = grid[day], candidates[key]
        raw[indices], allocated[indices], fallback[indices] = source.raw[indices], source.allocated[indices], source.fallback[indices]
    return Prediction(raw, allocated, fallback)


def breakdowns(frame):
    expected = frame.b2Allocated.to_numpy()
    result = [("expected", str(n), f"{2*n}–{2*n+2} dk", (expected >= n*120) &
               (expected < (n+1)*120 if n < 11 else expected <= 1440)) for n in range(12)]
    margin = np.abs(frame.margin.to_numpy(dtype=float))
    result.append(("margin", "tie", "Berabere", margin == 0))
    for lower, upper in ((1,5),(6,10),(11,15),(16,20)):
        result.append(("margin", f"{lower}-{upper}", f"{lower}–{upper} sayı", (margin >= lower) & (margin <= upper)))
    result.extend((("margin", "21plus", "21+ sayı", margin > 20),
                   ("condition", "recentTransfer", "Yeni takımda ilk beş kadro maçı", frame.isTransfer.to_numpy(bool) & (frame.teamAppearances.to_numpy() < 5)),
                   ("condition", "threePlusFouls", "H1'de 3+ faul", frame.h1Fouls.to_numpy() >= 3)))
    return result

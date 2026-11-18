"""Pregame same-team/season roster history, held fixed for all archived forecast sources."""
from collections import defaultdict, deque
from fractions import Fraction
from hashlib import sha256
import json
from pathlib import Path

import numpy as np
import pandas as pd

WINDOWS = (0, 5, 10, 20)
YEARS = (2023, 2024, 2025, 2026)
KEYS = ["gameId", "teamSeasonId", "playerId"]


def require(ok, message):
    if not ok:
        raise ValueError(message)


def load_inputs(workspace, settings):
    frames, hashes = [], {}
    for year in YEARS:
        path = workspace / "inputs" / f"{year}.pkl"
        digest = sha256(path.read_bytes()).hexdigest()
        require(digest == settings["sourceInputSha256"][str(year)], "R13 girdi özeti değişti.")
        f = pd.read_pickle(path)
        require(f.gameDate.is_monotonic_increasing and f.seasonEndYear.eq(year).all(), "Kaynak sezon veya gün sırası farklı.")
        frames.append(f)
        hashes[str(year)] = digest
    full = pd.concat(frames, ignore_index=True)
    require(not full.duplicated(KEYS).any(), "Tekrarlanan oyuncu-maç kaydı.")
    return full, hashes


def compute(full):
    """A whole NBA day is projected before any of that day's observations enter history."""
    records = []
    histories = defaultdict(list)
    for day, today in full.groupby("gameDate", sort=True):
        pending = []
        for item in today.itertuples(index=False):
            key = item.seasonEndYear, item.teamSeasonId, item.playerId
            old = histories[key]
            if item.isScored:
                for window in WINDOWS:
                    selected = old[-window:] if window else old
                    values = [total for _, total in selected if total is not None]
                    records.append((item.gameId,item.teamSeasonId,item.playerId,window,len(values),sum(values),
                                    Fraction(sum(values),len(values)) if values else None,
                                    selected[-1][0] if selected else None))
            known = np.isfinite(item.h1Seconds) and np.isfinite(item.actualH2Seconds)
            total = int(item.h1Seconds + item.actualH2Seconds) if known else None
            require(total is None or 0 <= total <= 2880, "Geçersiz geçmiş normal süre.")
            pending.append((key,total))
        for key,total in pending:
            histories[key].append((day,total))
    result = pd.DataFrame(records,columns=KEYS+["window","past_count","past_total_seconds","fraction","last_observed_day"])
    # Fraction comparisons retain exact ties across distinct valid-game counts.
    result["usage_rank"] = None
    for _, positions in result.groupby(["gameId","teamSeasonId","window"],sort=False).indices.items():
        known = [(result.fraction.iat[i],i) for i in positions if result.fraction.iat[i] is not None]
        counts = defaultdict(int)
        for value,_ in known:
            counts[value] += 1
        ranks, rank = {},1
        for value in sorted(counts,reverse=True):
            ranks[value] = rank
            rank += counts[value]
        for value,i in known:
            result.iat[i,result.columns.get_loc("usage_rank")] = ranks[value]
    scored = full.loc[full.isScored].reset_index(drop=True).copy()
    scored["row_id"] = np.arange(len(scored),dtype=np.int32)
    result = result.merge(scored[KEYS+["row_id"]],on=KEYS,validate="many_to_one",sort=False)
    require(len(result) == len(scored)*len(WINDOWS), "Geçmiş pencere kapsamı farklı.")
    return scored,result

"""Halftime score, role interactions and strictly prior fourth-quarter use for R09."""
from collections import deque
from hashlib import sha256
import json

import numpy as np
import pandas as pd

from features import BASE08, RAW, SOURCE_SQL, load_season

Q4_WINDOW = 4
BASELINE = BASE08 + RAW
SCORE = ("signedMargin", "absoluteMargin", "missingMargin")
# H1-playing bench is the reference group for the explicit margin interactions.
ROLE_GROUPS = ("starter", "bench_zero", "unknown")
INTERACTIONS = tuple(f"{group}_{score}" for group in ROLE_GROUPS for score in SCORE[:2])
Q4 = ("priorQ4Games", "priorQ4PlayRate", "priorQ4MeanSeconds")
VARIANTS = {
    "base": BASELINE,
    "margin": BASELINE + SCORE,
    "role_margin": BASELINE + SCORE + INTERACTIONS,
    "q4": BASELINE + SCORE + INTERACTIONS + Q4,
}


def read_targets(conn, snapshot_id, year):
    """Read immutable, roster-specific outcomes separately from the feature table."""
    history = {}
    for gid, digest, payload in conn.execute("""
        SELECT g.game_id,g.target_hash,t.payload FROM ml.h2_snapshot_games g
        JOIN ml.h2_snapshot_targets t ON t.hash=g.target_hash
        WHERE g.run_id=%s AND g.season_end_year=%s AND g.exclusion_reason IS NULL
    """, (snapshot_id, year)):
        if sha256(payload.encode()).hexdigest() != digest:
            raise ValueError(f"R03 hedef özeti uyuşmuyor: {gid}.")
        for p in json.loads(payload):
            key = (gid, p["teamSeasonId"], p["playerId"])
            q3, q4, h2 = p["q3Seconds"], p["q4Seconds"], p["h2Seconds"]
            expected = q3 + q4 if q3 is not None and q4 is not None else None
            if (key in history or p["gameId"] != gid or h2 != expected
                    or any(q is not None and not 0 <= q <= 720 for q in (q3, q4))):
                raise ValueError(f"Geçersiz R03 çeyrek hedefi: {key}.")
            history[key] = (q4, h2)
    return history


def add_q4_history(frame, targets):
    """Project all players on a day before appending any Q4 outcomes from that day."""
    if not frame.gameDate.is_monotonic_increasing or frame.seasonEndYear.nunique() != 1:
        raise ValueError("R09 geçmişi tarih sıralı tek sezon üzerinden oluşturulmalı.")
    rows = []
    stints = {}
    for _, day in frame.groupby("gameDate", sort=False):
        pending = []
        for r in day[["gameId", "teamSeasonId", "playerId", "actualH2Seconds"]].itertuples(index=False):
            key = (r.gameId, r.teamSeasonId, r.playerId)
            q4, h2 = targets.pop(key)
            if (pd.isna(r.actualH2Seconds) and h2 is not None
                    or pd.notna(r.actualH2Seconds) and r.actualH2Seconds != h2):
                raise ValueError(f"R03 ve R08 oyuncu hedefi uyuşmuyor: {key}.")
            team, history = stints.get(r.playerId, (None, ()))
            known = [q for q in history if q is not None] if team == r.teamSeasonId else []
            n = len(known)
            rows.append((n, sum(q > 0 for q in known) / n if n else 0, sum(known) / n if n else 0))
            pending.append((r.playerId, r.teamSeasonId, q4))
        for player, team, q4 in pending:
            if player not in stints or stints[player][0] != team:
                stints[player] = (team, deque(maxlen=Q4_WINDOW))
            stints[player][1].append(q4)
    if targets:
        raise ValueError("R03 arşivinde eşleşmeyen Q4 gözlemleri var.")
    frame[list(Q4)] = np.asarray(rows, dtype=float)


def load_r09(conn, year, source_id):
    frame = load_season(conn, year, source_id)
    snapshot_id = conn.execute(SOURCE_SQL, (source_id,)).fetchone()[3]
    # R08 has the signed team score for scored games. The unscored October–December
    # warm-up is reconstructed from the frozen halftime scores in the same R03 source.
    warm = ~frame.isScored
    if warm.any():
        game_ids = frame.loc[warm, "gameId"].unique().tolist()
        scores = {(gid, s["teamSeasonId"]): s["scoreDifference"] for gid, payload in conn.execute("""
            SELECT g.game_id,i.payload::jsonb->'teamScores' FROM ml.h2_snapshot_games g
            JOIN ml.h2_snapshot_inputs i ON i.hash=g.input_hash
            WHERE g.run_id=%s AND g.game_id=ANY(%s) AND g.exclusion_reason IS NULL
        """, (snapshot_id, game_ids)) for s in payload}
        frame.loc[warm, "margin"] = [scores[(r.gameId, r.teamSeasonId)] for r in
                                      frame.loc[warm, ["gameId", "teamSeasonId"]].itertuples()]
    frame["signedMargin"] = frame.margin.fillna(0)
    frame["absoluteMargin"] = frame.signedMargin.abs()
    frame["missingMargin"] = frame.margin.isna()
    for group in ROLE_GROUPS:
        for score in SCORE[:2]:
            frame[f"{group}_{score}"] = frame[score] * (frame.group == group)
    add_q4_history(frame, read_targets(conn, snapshot_id, year))
    archive_columns = ["gameDate", "gameId", "seasonEndYear", "teamSeasonId", "playerId", "playerName", "isScored",
                       "group", "margin", "h1Seconds", "actualH2Seconds", "r04Seconds", "r05Seconds"]
    return frame[archive_columns + list(VARIANTS["q4"])]

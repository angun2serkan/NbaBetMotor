"""Rebuild the full H1 research matrix from two frozen feature definitions, preserving labels separately in use."""
from concurrent.futures import ProcessPoolExecutor
import hashlib
import json
import os
from pathlib import Path

from design import COMPARISON, FULL
from features import SOURCE_SQL, load_season
from r09_features import INTERACTIONS, Q4, SCORE, ROLE_GROUPS, add_q4_history, read_targets
import pandas as pd
import psycopg

YEARS = (2023, 2024, 2025, 2026)


def source_info(conn, allocation):
    row = conn.execute("""SELECT a.document->'sources', c.settings FROM ml.h2_allocation_reports a
        JOIN ml.h2_comparison_runs c ON c.id=a.source_run_id
        WHERE a.id=%s AND a.document IS NOT NULL AND c.status='completed'""", (allocation,)).fetchone()
    if row is None:
        raise ValueError("Yayımlanmış R11 ve R09 kaynakları gerekli.")
    return row


def prepare_one(root, year, sources, code_hash):
    destination = root / "inputs" / f"{year}.pkl"
    note = destination.with_suffix(".json")
    identity = {"year": year, "sources": sources, "trainingCodeHash": code_hash}
    if note.exists() and destination.is_file():
        saved = json.loads(note.read_text())
        if saved["identity"] == identity and hashlib.sha256(destination.read_bytes()).hexdigest() == saved["sha256"]:
            return
    with psycopg.connect(autocommit=True) as conn:
        frame = load_season(conn, year, sources["performanceRunId"])
        snapshot = sources["snapshotRunId"]
        if str(conn.execute(SOURCE_SQL, (sources["performanceRunId"],)).fetchone()[3]) != snapshot:
            raise ValueError("R03/R08 arşiv zinciri uyuşmuyor.")
        warm = ~frame.isScored
        if warm.any():
            warm_ids = frame.loc[warm, "gameId"].unique().tolist()
            scores = {(g, s["teamSeasonId"]): s["scoreDifference"] for g, payload in conn.execute("""
                SELECT g.game_id, i.payload::jsonb->'teamScores' FROM ml.h2_snapshot_games g
                JOIN ml.h2_snapshot_inputs i ON i.hash=g.input_hash
                WHERE g.run_id=%s AND g.game_id=ANY(%s) AND g.exclusion_reason IS NULL
            """, (snapshot, warm_ids)) for s in payload}
            frame.loc[warm, "margin"] = [scores[g, team] for g, team in
                frame.loc[warm, ["gameId", "teamSeasonId"]].itertuples(index=False, name=None)]
        frame["signedMargin"] = frame.margin.fillna(0)
        frame["absoluteMargin"] = frame.signedMargin.abs()
        frame["missingMargin"] = frame.margin.isna()
        for group in ROLE_GROUPS:
            for col in SCORE[:2]:
                frame[f"{group}_{col}"] = frame[col] * (frame.group == group)
        add_q4_history(frame, read_targets(conn, snapshot, year))
    frame["h1Fouls"] = frame.totalFouls * 3
    if not frame.gameDate.is_monotonic_increasing or frame.duplicated(["gameId","teamSeasonId","playerId"]).any():
        raise ValueError("Oyuncu-maç kronolojisi veya kimliği uyuşmuyor.")
    frame["fullAvailable"] = frame[list(FULL)].notna().all(axis=1)
    meta = ["gameDate","gameId","teamSeasonId","playerId","playerName","seasonEndYear","group","margin",
            "h1Seconds","h1Fouls","totalFouls","actualH2Seconds","isScored","fullAvailable"]
    result = frame[list(dict.fromkeys(meta + list(FULL)))].reset_index(drop=True)
    tmp = destination.with_suffix(f".{os.getpid()}.tmp")
    result.to_pickle(tmp)
    digest = hashlib.sha256(tmp.read_bytes()).hexdigest()
    tmp.replace(destination)
    side_tmp = note.with_suffix(f".{os.getpid()}.tmp")
    side_tmp.write_text(json.dumps({"identity": identity, "sha256": digest, "rows": len(result),
                                  "scoredDays": int(result[result.isScored].gameDate.nunique())}))
    side_tmp.replace(note)
    print(year, "girdi hazır", len(result), flush=True)


def input_signature():
    digest = hashlib.sha256()
    for name in (Path(__file__), Path(__file__).with_name("design.py"), COMPARISON / "training" / "features.py",
                 COMPARISON / "training" / "r09_features.py"):
        digest.update(name.read_bytes())
    return digest.hexdigest()


def prepare(root, allocation):
    (root / "inputs").mkdir(parents=True, exist_ok=True)
    with psycopg.connect(autocommit=True) as conn:
        sources, _ = source_info(conn, allocation)
    digest = input_signature()
    with ProcessPoolExecutor(max_workers=2) as pool:
        tasks = [pool.submit(prepare_one,root,year,sources,digest) for year in YEARS]
        for task in tasks:
            task.result()


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace", required=True, type=Path)
    parser.add_argument("--allocation", required=True)
    args = parser.parse_args()
    prepare(args.workspace, args.allocation)

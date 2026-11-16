"""Exercise the forecast/score boundary and restart path in a disposable PostgreSQL database."""
import os
from pathlib import Path
import tempfile
import unittest.mock as mock
import uuid

import numpy as np
import pandas as pd
import psycopg
from psycopg import sql

import worker


def input_frame():
    records = []
    for d in range(3):
        for p in range(40):
            row = {col: (p + i) % 7 for i, col in enumerate(worker.VARIANTS["R04"]["h1"])}
            row.update(day=d, gameDate=f"2023-01-0{d+1}", gameId=d + 1, teamSeasonId=1, playerId=p,
                playerName=f"Test {p}", group="starter", margin=0, h1Seconds=500, r04Seconds=None,
                r05Seconds=None, actualH2Seconds=400 + p*10, isScored=d > 0)
            records.append(row)
    return pd.DataFrame(records)


def verify(run_conn, source_id, tmp):
    def new_run():
        run_id = uuid.uuid4()
        run_conn.execute("INSERT INTO ml.h2_comparison_runs(id,idempotency_key,title,status,settings,source_run_id) "
                         "VALUES (%s,%s,'Verification','running','{}',%s)", (run_id, str(run_id), source_id))
        return run_id
    def rows(run_id):
        return run_conn.execute("SELECT game_id,player_id,actual,predictions FROM ml.h2_comparison_rows "
                                "WHERE run_id=%s ORDER BY game_id,player_id", (run_id,)).fetchall()
    def run(run_id, path):
        worker.run_cell(run_id, path, "R04", "ridge", 2023, {"alpha": 1})

    frame = input_frame()
    path = Path(tmp) / "source.pkl"
    frame.to_pickle(path)
    normal = new_run()
    run(normal, path)
    original = rows(normal)
    interrupted = new_run()
    with mock.patch.object(worker, "score_archive", side_effect=InterruptedError("Test interruption")):
        try:
            run(interrupted, path)
        except InterruptedError:
            pass
        else:
            raise AssertionError("Fault injection failed")
    frozen = rows(interrupted)
    assert len(frozen) == 40 and all(row[2] is None for row in frozen)
    assert all(row[3]["h1"] is not None for row in frozen)
    assert len(run_conn.execute("SELECT day FROM ml.h2_comparison_days WHERE run_id=%s", (interrupted,)).fetchall()) == 0
    # Of the two scored days only the second may train again during this resumed cell.
    with mock.patch.object(worker, "score_day", wraps=worker.score_day) as fit:
        run(interrupted, path)
        assert fit.call_count == 1
        run(interrupted, path)
        assert fit.call_count == 1
    assert rows(interrupted) == original and len(original) == 80

    # Give the first scored day dramatically different realized outcomes. Its own predictions must be identical.
    frame.loc[frame.day == 1, "actualH2Seconds"] = 30
    changed_path = Path(tmp) / "changed.pkl"
    frame.to_pickle(changed_path)
    changed = new_run()
    run(changed, changed_path)
    changed_rows = rows(changed)
    assert all(a[3] == b[3] for a, b in zip(original[:40], changed_rows[:40], strict=True))
    assert all(a[3] != b[3] for a, b in zip(original[40:], changed_rows[40:], strict=True))


if __name__ == "__main__":
    test_db = "nba_h2_comparison_test_" + uuid.uuid4().hex
    with psycopg.connect("", autocommit=True) as admin:
        admin.execute(sql.SQL("CREATE DATABASE {} TEMPLATE template0").format(sql.Identifier(test_db)))
        try:
            with mock.patch.dict(os.environ, {"PGDATABASE": test_db}), worker.connection() as conn, tempfile.TemporaryDirectory() as tmp:
                conn.execute("CREATE SCHEMA ml; CREATE TABLE ml.h2_performance_runs (id uuid PRIMARY KEY)")
                source = uuid.uuid4()
                conn.execute("INSERT INTO ml.h2_performance_runs VALUES (%s)", (source,))
                migration = Path(__file__).resolve().parents[2] / "src/NbaBetMotor.Infrastructure/DataAccess/Migrations/Sql/h2-model-comparisons.sql"
                conn.execute(migration.read_text())
                verify(conn, source, tmp)
                print("Verified persisted predictions before outcomes, interrupted-day recovery, repeat idempotency and chronological training.")
        finally:
            admin.execute(sql.SQL("DROP DATABASE {}").format(sql.Identifier(test_db)))

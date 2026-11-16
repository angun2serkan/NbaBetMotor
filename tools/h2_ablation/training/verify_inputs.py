"""Compare all R12 input columns to the original R04–R09 feature builders at their public entry points."""
import argparse
import json
from pathlib import Path
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[2] / "h2_comparison"))
import numpy as np
import pandas as pd
import psycopg
from features import load_season
from r09_features import INTERACTIONS, Q4, SCORE, load_r09


def verify(conn, root, run):
    (settings,) = conn.execute("SELECT settings FROM ml.h2_ablation_runs WHERE id=%s",(run,)).fetchone()
    performance = settings["sources"]["performanceRunId"]
    full = settings["featureColumns"]["full"]
    late = set(SCORE + INTERACTIONS + Q4)
    ids = ["gameDate","gameId","teamSeasonId","playerId"]
    records = []
    for year in range(2023,2027):
        frame = pd.read_pickle(root/"inputs"/f"{year}.pkl")
        counted = []
        for builder,columns in ((load_season,[c for c in full if c not in late]),
                                (load_r09,[c for c in full if c in late])):
            source = builder(conn,year,performance)
            np.testing.assert_array_equal(frame[ids].to_numpy(),source[ids].to_numpy())
            for column in columns:
                np.testing.assert_allclose(frame[column].to_numpy(dtype=float),source[column].to_numpy(dtype=float),
                                           rtol=0,atol=0,equal_nan=True,err_msg=f"{year} {column}")
            counted.extend(columns)
        if len(set(counted)) != len(full):
            raise ValueError("Bazı girdiler kaynakla doğrulanmadı.")
        records.append(dict(season=year,candidateAndWarmupRows=len(frame),columns=len(counted),
                            comparedValues=len(frame)*len(counted),fullInputsAvailable=int(frame.fullAvailable.sum())))
        print(year,records[-1]["comparedValues"],flush=True)
    return dict(runId=run,performanceRunId=performance,seasons=records,
                comparedValues=sum(x["comparedValues"] for x in records),
                rule="All archived columns and roster/date keys exactly equal (missing matches missing).")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",required=True,type=Path)
    parser.add_argument("--run",required=True)
    parser.add_argument("--output",required=True,type=Path)
    args = parser.parse_args()
    with psycopg.connect() as conn:
        result = verify(conn,args.workspace,args.run)
    args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")

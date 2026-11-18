"""Match all wide/default R13 packets to the original R12 full-model archive."""
import argparse
import json
from pathlib import Path

from checkpoint import unpack
import numpy as np
import psycopg


def verify(conn, run_id):
    source, total, done = conn.execute("""SELECT source_ablation_id,total_units,completed_units
        FROM ml.h2_tuning_runs WHERE id=%s""",(run_id,)).fetchone()
    if total != done:
        raise ValueError("Bütün R13 günlük adayları tamamlanmış olmalı.")
    packets = players = learned = 0
    for a,b,count,count12,size,size12 in conn.execute("""
        SELECT a.forecast_payload,b.forecast_payload,a.training_count,b.training_count,a.player_count,b.player_count
        FROM ml.h2_tuning_days a JOIN ml.h2_ablation_days b ON b.run_id=%s
            AND (b.season,b.model,b.day)=(a.season,a.model,a.day) AND b.variant='full'
        WHERE a.run_id=%s AND a.feature_set='wide' AND a.preset='default'
        """,(source,run_id)):
        current, previous = unpack(a),unpack(b)
        if count != count12 or len(current) != size or size != size12:
            raise ValueError("Kaynak eğitim/kadro sayıları farklı.")
        for column in ("game","team","player","prediction"):
            np.testing.assert_array_equal(current[column],previous[column])
        packets += 1
        players += len(current)
        learned += int(np.isfinite(current["prediction"]).sum())
    if packets != total//9:
        raise ValueError("Eksik geniş/başlangıç tahmin paketi var.")
    return dict(runId=str(run_id),sourceAblationId=str(source),exactMatchingPackets=packets,
                playerForecasts=players,learnedForecasts=learned,missingForecasts=players-learned,
                maximumDifferenceSeconds=0)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run",required=True)
    parser.add_argument("--output",required=True,type=Path)
    args = parser.parse_args()
    with psycopg.connect() as conn:
        result = verify(conn,args.run)
    args.output.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")
    print(result)

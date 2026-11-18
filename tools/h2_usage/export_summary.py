"""Export the published default-source group measurements as a compact repository artifact."""
import argparse
from decimal import Decimal
import json
from pathlib import Path
import uuid

import psycopg


QUERY = """
WITH facts AS (
    SELECT b.game_id,b.player_id,b.actual,w.history_window,w.past_avg_seconds,w.usage_rank,
           f.raw,f.allocated,f.fallback
    FROM ml.h2_usage_rows b JOIN ml.h2_usage_windows w USING(run_id,row_id)
    JOIN ml.h2_usage_forecasts f USING(run_id,row_id)
    WHERE b.run_id=%s AND f.source_id=%s
), largest AS (SELECT coalesce(max(usage_rank),1) AS rank FROM facts),
groups AS (
    SELECT f.*,p.stage,p.prediction,g.kind,g.value,p.prediction-f.actual AS error
    FROM facts f CROSS JOIN largest
    CROSS JOIN LATERAL (VALUES ('raw',f.raw),('allocated',f.allocated::numeric)) p(stage,prediction)
    CROSS JOIN LATERAL (
        SELECT 'minutes' AS kind,CASE WHEN past_avg_seconds IS NULL THEN -1
            ELSE least(floor(past_avg_seconds/480)::int,5) END AS value
        UNION ALL SELECT 'rank',coalesce(usage_rank,-1)
        UNION ALL SELECT 'topk',k FROM generate_series(1,largest.rank) k WHERE usage_rank<=k
        UNION ALL SELECT 'topk',-1 WHERE usage_rank IS NULL
    ) g WHERE p.prediction IS NOT NULL
)
SELECT history_window,stage,kind,value,count(*) AS player_games,count(DISTINCT game_id) AS games,
       count(DISTINCT player_id) AS players,avg(abs(error)) AS mae_seconds,
       avg(error) AS bias_seconds,avg(prediction) AS mean_prediction_seconds,avg(actual) AS mean_actual_seconds,
       100.0*count(*) FILTER(WHERE error>0)/count(*) AS over_percent,
       100.0*count(*) FILTER(WHERE error<0)/count(*) AS under_percent,
       100.0*count(*) FILTER(WHERE error=0)/count(*) AS exact_percent,
       -avg(error) FILTER(WHERE error<0) AS mean_under_seconds,
       avg(error) FILTER(WHERE error>0) AS mean_over_seconds,count(*) FILTER(WHERE fallback) AS fallback_player_games
FROM groups GROUP BY history_window,stage,kind,value ORDER BY history_window,stage,kind,value
"""


def export(conn, report, source_key):
    source = conn.execute("""
        SELECT s.source_id,s.label,s.metadata,r.document->'scope'
        FROM ml.h2_usage_sources s JOIN ml.h2_published_usage_reports r ON r.id=s.run_id
        WHERE s.run_id=%s AND s.key=%s
        """,(report,source_key)).fetchone()
    if source is None:
        raise ValueError("Yayımlanmış kaynak bulunamadı.")
    sid,label,metadata,scope = source
    values = []
    with conn.cursor() as cur:
        cur.execute(QUERY,(report,sid))
        fields = [column.name for column in cur.description]
        for row in cur:
            item = dict(zip(fields,row,strict=True))
            if item["value"] == -1:
                item["label"] = "Geçmiş yok"
            elif item["kind"] == "minutes":
                n = item["value"]
                item["label"] = f"{n*8}–{(n+1)*8} dakika"
            else:
                item["label"] = str(item["value"])
            values.append(item)
    return dict(reportId=str(report),sourceKey=source_key,sourceId=sid,label=label,scope=scope,
        explanation=f"R14 arşiv incelemesindeki {label} kaynağı. "
            "Gruplama ilgili maçtan önceki aynı takım ve sezon kadro maçlarının H1+H2 ortalamasıdır. "
            "Ham ve 120 dakika dağıtımı sonrası sonuçlar dört geçmiş penceresiyle verilir. "
            "Eşit ortalamalar aynı sırayı paylaşır. İlk k görünümü eşitlik nedeniyle k'dan fazla oyuncu içerebilir.",
        sourceMetadata=metadata,displayBandMinutes=8,results=values)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run",type=uuid.UUID,required=True)
    parser.add_argument("--source",default="r13/catboost/core/tuned")
    parser.add_argument("--proof",type=Path,required=True)
    args = parser.parse_args()
    with psycopg.connect() as conn:
        conn.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY")
        result = export(conn,args.run,args.source)
    args.proof.write_text(json.dumps(result,ensure_ascii=False,indent=2,
        default=lambda v:float(v) if isinstance(v,Decimal) else str(v))+"\n")
    print("R14 grup sonuçları",len(result["results"]),flush=True)

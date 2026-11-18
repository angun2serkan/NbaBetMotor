"""Source adapters for already sealed forecasts. No learner is fitted."""
from collections import defaultdict
import zlib

import numpy as np

from history import KEYS, require

import sys
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from h2_allocation.reference import allocate, input_score

RECORD = np.dtype([("game","<i8"),("team","<i8"),("player","<i8"),("prediction","<f8")])


def reference(conn, allocation, frame):
    base, exact, allocated = np.empty(len(frame)),[None]*len(frame),np.empty(len(frame),dtype=np.int16)
    indexed = {tuple(key):i for i,key in enumerate(frame[KEYS].to_numpy())}
    names = {}
    for game,team,player,actual,h1,name,raw,value in conn.execute("""
        SELECT game_id,team_id,player_id,actual,h1,team_name,raw->>'b2',(allocated->>'b2')::int
        FROM ml.h2_allocation_rows WHERE report_id=%s
        """,(allocation,)):
        i = indexed[game,team,player]
        actual_h1 = frame.h1Seconds.iat[i]
        require(actual == frame.actualH2Seconds.iat[i] and
                (h1 == actual_h1 or h1 is None and np.isnan(actual_h1)), "R11 hedef veya H1 farklı.")
        base[i],exact[i],allocated[i] = float(raw),input_score(raw),value
        names[team] = name
    require(all(v is not None for v in exact), "R11 oyuncu kapsamı eksik.")
    return base,exact,allocated,names


def read_packets(conn, source, frame):
    """Return the actual archived vector, including unavailable model outputs."""
    model,variant,metadata = source["model"],source["variant"],source["metadata"]
    run = metadata["sourceRunId"]
    if source["study"] == "R12":
        query = """SELECT day::text,player_count,forecast_payload FROM ml.h2_ablation_days
                   WHERE run_id=%s AND model=%s AND variant=%s ORDER BY day"""
        parameters = (run,model,variant)
    elif metadata["kind"] == "candidate":
        features,preset = variant.split("/")
        query = """SELECT day::text,player_count,forecast_payload FROM ml.h2_tuning_days
                   WHERE run_id=%s AND model=%s AND feature_set=%s AND preset=%s ORDER BY day"""
        parameters = (run,model,features,preset)
    else:
        choice = "global" if metadata["kind"] == "global" else model+"/adaptive" if metadata["kind"] == "adaptive" else model+"/"+metadata["featureSet"]
        query = """SELECT d.day::text,d.player_count,d.forecast_payload FROM ml.h2_tuning_selections s
                   JOIN ml.h2_tuning_days d ON d.run_id=s.run_id AND d.day=s.day
                     AND d.model=s.selection->>'model' AND d.feature_set=s.selection->>'featureSet'
                     AND d.preset=s.selection->>'preset'
                   WHERE s.run_id=%s AND s.choice_key=%s ORDER BY d.day"""
        parameters = (run,choice)
    grid = frame.groupby("gameDate",sort=False).indices
    keys = frame[KEYS].to_numpy()
    output,seen = np.full(len(frame),np.nan),set()
    with conn.cursor(name="usage_packet_stream") as cursor:
        cursor.itersize = 128
        cursor.execute(query,parameters)
        for day,count,payload in cursor:
            require(day in grid and day not in seen,"Tahmin günü tekrarlı veya kaynak dışında.")
            seen.add(day)
            i = grid[day]
            packet = np.frombuffer(zlib.decompress(payload),dtype=RECORD)
            require(len(packet) == count == len(i), "Tahmin kadrosu sayısı farklı.")
            for col,name in enumerate(("game","team","player")):
                require(np.array_equal(packet[name],keys[i,col]), "Tahmin oyuncu kimlikleri farklı.")
            output[i] = packet["prediction"]
    require(seen == grid.keys() and not np.isinf(output).any(), "Arşivlenmiş tahmin günleri eksik.")
    finite = np.isfinite(output)
    require(np.all((output[finite] >= 0) & (output[finite] <= 1440)), "Ham tahmin sınırı geçersiz.")
    return output


def project(learned, frame, teams, base, exact, archived):
    missing = ~np.isfinite(learned)
    raw_text = [str(float(v)) if not absent else None for v,absent in zip(learned,missing,strict=True)]
    # B2 retains all System.Decimal digits, rather than passing through a binary float.
    from h2_allocation.reference import encode_seconds
    fallback_text = [encode_seconds(v) for v in exact]
    output = np.empty(len(frame),dtype=np.int16)
    players = frame.playerId.to_numpy()
    for members in teams:
        if missing[members].all():
            output[members] = archived[members]
        else:
            scores = {int(players[i]):exact[i] if missing[i] else input_score(raw_text[i]) for i in members}
            allocated = allocate(scores)
            require(allocated is not None, "Takım dağıtımı oluşturulamadı.")
            output[members] = [allocated[int(players[i])] for i in members]
    for i in np.flatnonzero(missing):
        raw_text[i] = fallback_text[i]
    return raw_text,output,missing


def native_source(conn, run, source, lineage):
    """Exact SQL numeric extraction for the original R04–R11 archives."""
    sid = source["source_id"]
    if source["study"] == "R11":
        query = """
            INSERT INTO ml.h2_usage_forecasts(run_id,source_id,row_id,raw,allocated,fallback)
            SELECT %s,%s,b.row_id,(a.raw->>%s)::numeric,(a.allocated->>%s)::int,false
            FROM ml.h2_allocation_rows a JOIN ml.h2_usage_rows b
              ON b.run_id=%s AND (b.game_id,b.team_id,b.player_id)=(a.game_id,a.team_id,a.player_id)
            WHERE a.report_id=%s AND b.actual=a.actual AND b.h1 IS NOT DISTINCT FROM a.h1
            """
        return conn.execute(query,(run,sid,source["model"],source["model"],run,lineage["allocation"])).rowcount
    query = """
        INSERT INTO ml.h2_usage_forecasts(run_id,source_id,row_id,raw,allocated,fallback)
        SELECT %s,%s,b.row_id,(a.predictions->>%s)::numeric,NULL,false
        FROM ml.h2_comparison_rows a JOIN ml.h2_usage_rows b
          ON b.run_id=%s AND (b.game_id,b.team_id,b.player_id)=(a.game_id,a.team_id,a.player_id)
        WHERE a.run_id=%s AND a.step=%s AND a.model=%s AND b.actual=a.actual AND b.h1 IS NOT DISTINCT FROM a.h1
        """
    return conn.execute(query,(run,sid,source["variant"],run,source["metadata"]["sourceRunId"],source["study"],source["model"])).rowcount


def copy_forecast(conn, run, source, raw_text, allocated, missing):
    with conn.cursor() as cursor, cursor.copy("""
        COPY ml.h2_usage_forecasts(run_id,source_id,row_id,raw,allocated,fallback) FROM STDIN
        """) as writer:
        prefix = str(run)+"\t"+str(source["source_id"])+"\t"
        for start in range(0,len(raw_text),10000):
            lines = [prefix+str(i)+"\t"+raw_text[i]+"\t"+str(int(allocated[i]))+"\t"+("t" if missing[i] else "f")+"\n"
                     for i in range(start,min(start+10000,len(raw_text)))]
            writer.write("".join(lines))

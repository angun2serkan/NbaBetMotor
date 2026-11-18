"""Publish a source-linked R14 archive audit. Existing forecasts are read without fitting models."""
import argparse
from decimal import Decimal, localcontext
from hashlib import sha256
import json
from pathlib import Path
import uuid

import numpy as np
import pandas as pd
import psycopg
from psycopg.types.json import Jsonb

from catalog import TUNING, source_metadata
from forecasts import copy_forecast, native_source, project, read_packets, reference
from history import KEYS, WINDOWS, compute, load_inputs, require

TITLE = "R14 · Geçmiş süre grupları ve takım içi sıralamada tahmin hatası"
VERSION = "r14-usage-audit-v1"


def code_hash():
    digest = sha256()
    for name in ("history.py","catalog.py","forecasts.py","publish.py"):
        digest.update(Path(__file__).with_name(name).read_bytes())
    return digest.hexdigest()


def identity(lineage):
    return uuid.uuid5(TUNING,VERSION+"/"+json.dumps(lineage,sort_keys=True))


def base_rows(conn, run, frame, histories, names, catalogs):
    existing = conn.execute("SELECT count(*) FROM ml.h2_usage_rows WHERE run_id=%s",(run,)).fetchone()[0]
    if existing:
        require(existing == len(frame), "Yarım kalmış temel oyuncu kaydı.")
        require(conn.execute("SELECT count(*) FROM ml.h2_usage_windows WHERE run_id=%s",(run,)).fetchone()[0]
                == len(histories), "Yarım kalmış geçmiş pencere kaydı.")
        return
    with conn.transaction(), conn.cursor() as cur:
        with cur.copy("""COPY ml.h2_usage_rows(run_id,row_id,game_id,team_id,player_id,season,day,actual,h1,margin,
            depth_first,starter,ahead_absent,player_name,team_name) FROM STDIN""") as writer:
            for r in frame.itertuples(index=False):
                depth_known = r.roleFirst or r.roleSecond or r.roleOther
                starter = None if r.starterUnknown else bool(r.starter)
                writer.write_row((run,r.row_id,r.gameId,r.teamSeasonId,r.playerId,r.seasonEndYear,r.gameDate,
                    int(r.actualH2Seconds),int(r.h1Seconds) if np.isfinite(r.h1Seconds) else None,
                    int(r.margin) if np.isfinite(r.margin) else None,bool(r.roleFirst) if depth_known else None,starter,
                    bool(r.aheadAbsent) if r.aheadPresent or r.aheadAbsent else None,r.playerName,names[r.teamSeasonId]))
        with cur.copy("""COPY ml.h2_usage_windows(run_id,row_id,history_window,past_count,past_total_seconds,
            past_avg_seconds,usage_rank,last_observed_day) FROM STDIN""") as writer:
            for r in histories.itertuples(index=False):
                with localcontext() as context:
                    context.prec = 38
                    mean = None if pd.isna(r.fraction) else str(Decimal(r.past_total_seconds)/Decimal(r.past_count))
                rank = None if pd.isna(r.usage_rank) else int(r.usage_rank)
                last = None if pd.isna(r.last_observed_day) else r.last_observed_day
                writer.write_row((run,r.row_id,r.window,r.past_count,r.past_total_seconds,mean,rank,last))
        with cur.copy("""COPY ml.h2_usage_sources(run_id,source_id,key,study,model,variant,label,source_report_id,metadata)
            FROM STDIN""") as writer:
            for s in catalogs:
                writer.write_row((run,s["source_id"],s["key"],s["study"],s["model"],s["variant"],s["label"],
                                  s["source_report_id"],Jsonb(s["metadata"])))


def finish_source(conn, run, source, count):
    values = conn.execute("""SELECT count(*),count(raw),count(allocated),count(*) FILTER(WHERE fallback),
        encode(sha256(convert_to(string_agg(
            row_id::text || '|' || coalesce(raw::text,'null') || '|' || coalesce(allocated::text,'null') || '|' || fallback::text,
            E'\n' ORDER BY row_id),'UTF8')),'hex')
        FROM ml.h2_usage_forecasts WHERE run_id=%s AND source_id=%s""",(run,source["source_id"])).fetchone()
    require(values[0] == count, "Tahmin kaynak kapsamı eksik.")
    if "allocated" in source["metadata"]["stages"]:
        invalid = conn.execute("""
            SELECT count(*) FROM (SELECT b.game_id,b.team_id,count(f.allocated) AS known,count(*) AS total,
                sum(f.allocated) AS seconds
                FROM ml.h2_usage_forecasts f JOIN ml.h2_usage_rows b USING(run_id,row_id)
                WHERE f.run_id=%s AND f.source_id=%s GROUP BY b.game_id,b.team_id) p
            WHERE known NOT IN (0,total) OR known=total AND seconds<>7200
            """,(run,source["source_id"])).fetchone()[0]
        require(invalid == 0,"Kaynak takım tahsisi eksik veya 120 dakika sınırını sağlamıyor.")
    data = dict(complete=True,eligiblePlayerGames=values[0],rawPlayerGames=values[1],allocatedPlayerGames=values[2],
                fallbackPlayerGames=values[3],teamBudgetVerified="allocated" in source["metadata"]["stages"],
                forecastSha256=values[4])
    conn.execute("UPDATE ml.h2_usage_sources SET metadata=metadata || %s WHERE run_id=%s AND source_id=%s",
                 (Jsonb(data),run,source["source_id"]))
    conn.execute("UPDATE ml.h2_usage_runs SET completed_units=completed_units+1,updated_at=now() WHERE id=%s",(run,))


def publish(conn, workspace, proof, stop_after=None):
    settings,lineage,catalogs = source_metadata(conn)
    run = identity(lineage)
    digest = code_hash()
    conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",(str(run),))
    saved = conn.execute("SELECT settings,status FROM ml.h2_usage_runs WHERE id=%s",(run,)).fetchone()
    if saved:
        if saved[0]["codeHash"] != digest:
            empty = conn.execute("SELECT NOT EXISTS (SELECT 1 FROM ml.h2_usage_rows WHERE run_id=%s)",(run,)).fetchone()[0]
            require(empty and saved[1] != "completed", "Kaydedilmiş R14 hesap sürümü farklı.")
            conn.execute("UPDATE ml.h2_usage_runs SET settings=jsonb_set(settings,'{codeHash}',%s) WHERE id=%s",
                         (Jsonb(digest),run))
        if saved[1] == "completed":
            print("R14 mevcut yayın",run,flush=True)
            write_proof(conn,run,proof)
            return run
    run_settings = dict(version=VERSION,codeHash=digest,lineage=lineage,sourceInputSha256=settings["sourceInputSha256"],
                        historyWindows=list(WINDOWS),sourceCount=len(catalogs),scope="R14_archive_first_part")
    conn.execute("""INSERT INTO ml.h2_usage_runs(id,settings,status,completed_units,total_units,unit_label)
        VALUES(%s,%s,'running',0,%s,'tahmin kaynağı') ON CONFLICT(id) DO NOTHING""",(run,Jsonb(run_settings),len(catalogs)))
    conn.execute("UPDATE ml.h2_usage_runs SET status='running',updated_at=now() WHERE id=%s",(run,))
    print("R14",run,"276 kaynak",flush=True)
    full,hashes = load_inputs(workspace,settings)
    frame,histories = compute(full)
    require(len(frame) == 110942,"Kaynak aday kapsamı farklı.")
    base,exact,archived,names = reference(conn,lineage["allocation"],frame)
    base_rows(conn,run,frame,histories,names,catalogs)
    teams = list(frame.groupby(["gameId","teamSeasonId"],sort=False).indices.values())
    completed = {sid for sid, in conn.execute("SELECT source_id FROM ml.h2_usage_sources WHERE run_id=%s AND metadata->>'complete'='true'",(run,))}
    smoke = [catalogs[0],next(s for s in catalogs if s["study"] == "R12"),
             next(s for s in catalogs if s["key"] == "r13/catboost/core/tuned")]
    ordered = smoke+[s for s in catalogs if s not in smoke]
    count_done = len(completed)
    for source in ordered:
        if source["source_id"] in completed:
            continue
        with conn.transaction():
            if source["study"] in ("R04","R05","R06","R07","R08","R09","R11"):
                require(native_source(conn,run,source,lineage) == len(frame), "Özgün kaynak oyuncu-maç kapsamı farklı.")
            else:
                learned = read_packets(conn,source,frame)
                raw,allocated,missing = project(learned,frame,teams,base,exact,archived)
                copy_forecast(conn,run,source,raw,allocated,missing)
            finish_source(conn,run,source,len(frame))
        count_done += 1
        print(f"{count_done}/{len(catalogs)} {source['key']}",flush=True)
        if stop_after is not None and count_done >= stop_after:
            print("R14 kontrol noktası",run,flush=True)
            return run
    document = dict(
        summary="Geçmiş süre düzeyi ve takım içi sıraya göre dört modelin arşivlenmiş tahminleri incelenir. Ana ölçü H2 ortalama mutlak hatasıdır. Fazla, eksik ve tam eşleşme oranları aynı oyuncu-maçlarda hesaplanır.",
        scope=dict(eligiblePlayerGames=len(frame),eligibleGames=int(frame.gameId.nunique()),
                   eligibleTeamGames=len(teams),seasons=[2023,2024,2025,2026],
                   firstScoredDate=str(frame.gameDate.min()),lastScoredDate=str(frame.gameDate.max()),
                   historyWindows=list(WINDOWS),sources=len(catalogs)),
        settings=dict(run_settings,defaultSourceKey="r13/catboost/core/tuned",defaultStage="allocated",
                      defaultWindow=0,defaultWidthMinutes=8,
                      historyRule="Aynı takım ve sezonda yalnız önceki NBA maç günlerinin geçerli H1+H2 toplamları. Kadrodaki geçerli sıfırlar dahildir.",
                      windowRule="Son 5/10/20 kadro kaydı içindeki geçerli eşlenmiş süreler kullanılır. Sezon içi pencere bütün önceki kadro kayıtlarını kapsar.",
                      rankRule="İlgili maçın aday kadrosunda geçmiş ortalama süre büyükten küçüğe sıralanır. Eşit ortalamalar aynı sırayı paylaşır.",
                      interpretation="Bu rapor mevcut tahminleri yeniden değerlendirir. Girdi veya grup düzeltmesinin tahmine katkısı sonraki model deneylerinde sınanır."),
        sources=lineage,
        sourceCoverage=dict(R04_R09=100,R11=7,R12=116,R13=53,
            R10="R10, R04–R09 tahminlerinden üretilmiş araştırma özetleridir. Ayrı tahmin kaynağı olarak tekrar sayılmaz."),
        verification=dict(inputSha256=hashes,historyRecords=len(histories),forecastRecords=len(frame)*len(catalogs),
                          sourceCount=len(catalogs),codeHash=digest))
    with conn.transaction():
        count = conn.execute("SELECT count(*) FROM ml.h2_usage_sources WHERE run_id=%s AND metadata->>'complete'='true'",(run,)).fetchone()[0]
        require(count == len(catalogs),"Tamamlanmış kaynak sayısı eksik.")
        conn.execute("""INSERT INTO ml.h2_usage_reports(id,title,document) VALUES(%s,%s,%s)
            ON CONFLICT(id) DO UPDATE SET document=EXCLUDED.document,title=EXCLUDED.title""",(run,TITLE,Jsonb(document)))
        require(conn.execute("""UPDATE ml.h2_usage_runs SET status='completed',completed_units=total_units,updated_at=now()
            WHERE id=%s AND status='running'""",(run,)).rowcount == 1,"R14 yayın durumu değişti.")
    print("R14 yayımlandı",run,flush=True)
    write_proof(conn,run,proof)
    return run


def write_proof(conn, run, path):
    if path:
        document = conn.execute("SELECT document FROM ml.h2_usage_reports WHERE id=%s",(run,)).fetchone()[0]
        path.write_text(json.dumps(dict(id=str(run),**document),indent=2,ensure_ascii=False)+"\n")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",type=Path,required=True)
    parser.add_argument("--proof",type=Path)
    parser.add_argument("--stop-after",type=int)
    args = parser.parse_args()
    with psycopg.connect(autocommit=True) as conn:
        require(args.stop_after is None or 1 <= args.stop_after <= 276,"Kaynak sınırı 1–276 olmalıdır.")
        publish(conn,args.workspace,args.proof,args.stop_after)


if __name__ == "__main__":
    main()

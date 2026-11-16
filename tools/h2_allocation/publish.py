"""Produce the R11 reference and allocation archive from the frozen R09/q4 and R03 reports."""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import uuid

import psycopg
from psycopg.types.json import Jsonb

from archive import COLUMNS, replay, require, sources
from metrics import load_frame, scope, slice_results
from reference import BUDGET, CAP, MIN_GAMES, PRIOR, WINDOW, METHODS


TITLE = "R11 · B0/B1/B2 ve dört modelde takım dakika dağıtımı"
METHODS_INFO = [
    ("b0","B0","H1 süresi. H1’i sıfır olan ilk beş dışındaki oyuncuda H1 katılımı veya geçmişte pozitif H2 varsa 120 sn."),
    ("b1","B1","Son 10 uygun maçın H2 ortalaması. Beşten az geçerli gözlemde aynı tarihsel role sahip takım veya lig oyuncularıyla ağırlıklandırılır. Yeterli rol kaynağı yoksa B0 kullanılır."),
    ("b2","B2","%75 gözlenen H1 + %25 B1. B1 yeterli geçmiş bulamadığı için B0’a döndüğünde sonuç doğrudan B0’dır."),
    ("ridge","Ridge","R09 · geçmiş Q4 dahil son sürümün arşivlenmiş devre tahmini."),
    ("random_forest","Random Forest","R09 · geçmiş Q4 dahil son sürümün arşivlenmiş devre tahmini."),
    ("catboost","CatBoost","R09 · geçmiş Q4 dahil son sürümün arşivlenmiş devre tahmini."),
    ("ebm","EBM","R09 · geçmiş Q4 dahil son sürümün arşivlenmiş devre tahmini."),
]


def algorithm_version():
    digest = sha256()
    for name in ("reference.py","archive.py","metrics.py","publish.py"):
        digest.update(Path(__file__).with_name(name).read_bytes())
    return digest.hexdigest()


def score(conn, report, labels):
    conn.execute("CREATE TEMP TABLE r11_actual(game_id bigint,team_id bigint,player_id bigint,actual int,"
                 "PRIMARY KEY(game_id,team_id,player_id)) ON COMMIT DROP")
    with conn.cursor() as cur, cur.copy("COPY r11_actual FROM STDIN") as writer:
        for row in labels:
            writer.write_row(row)
    expected, = conn.execute("SELECT count(*) FROM ml.h2_allocation_rows WHERE report_id=%s",(report,)).fetchone()
    require(len(labels) == expected, "Tahmin/gerçekleşen satır sayıları farklı.")
    updated = conn.execute("""
        WITH targets AS (
            SELECT a.*,bool_and(actual IS NOT NULL) OVER (PARTITION BY game_id,team_id) AS complete
            FROM r11_actual a)
        UPDATE ml.h2_allocation_rows r SET actual=t.actual,is_common=(r.is_common AND t.complete),
            reference_team=(r.reference_team AND t.complete),
            team_status=CASE WHEN NOT t.complete THEN 'missing_actual' ELSE r.team_status END
        FROM targets t WHERE r.report_id=%s AND (r.game_id,r.team_id,r.player_id)=(t.game_id,t.team_id,t.player_id)
    """, (report,)).rowcount
    require(updated == expected, "Donmuş kadroya ait olmayan hedef bulundu.")


def build(conn, comparison, report, version):
    source = sources(conn, comparison)
    source["researchVersion"] = version
    conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",(str(report),))
    existing = conn.execute("SELECT document FROM ml.h2_allocation_reports WHERE id=%s",(report,)).fetchone()
    if existing and existing[0] is not None:
        require(existing[0]['sources'] == source, "Yayımlanmış veri kaynağı uyuşmuyor.")
        return existing[0]
    conn.execute("""INSERT INTO ml.h2_allocation_reports(id,source_run_id,title) VALUES (%s,%s,%s)
        ON CONFLICT(id) DO NOTHING""",(report, comparison, TITLE))
    labels, warm = replay(conn, report, source)
    with conn.transaction():
        score(conn, report, labels)
        frame = load_frame(conn, report)
        results = slice_results(frame)
        pooled = results[0,'all']['methods']
        best = min(pooled,key=lambda row:row['allocatedMaeSeconds'])
        names = {key:name for key,name,_ in METHODS_INFO}
        summary = (f"Ortak oyuncu-maçlarda dağıtım sonrası en düşük ortalama mutlak hata {names[best['id']]} için "
                   f"{best['allocatedMaeSeconds']:.2f} saniye.").replace('.',',').rstrip(',')+'.'
        method_settings = dict(alpha=0.75,historyWindow=WINDOW,minHistoryGames=MIN_GAMES,benchPriorSeconds=PRIOR,
                               teamBudgetSeconds=BUDGET,playerCapSeconds=CAP,sourceVariant="q4",
                               allocation="bounded_least_squares_largest_remainder",historySeasons="current_and_previous")
        counts = {m:{k:int(v) for k,v in frame[f'{m}_source'].value_counts().items()} for m in ("b0","b1","b2")}
        status = frame.drop_duplicates('teamKey').team_status.value_counts()
        doc = dict(summary=summary,scope=scope(frame,warm),settings=method_settings,sources=source,
                   sourceCounts=counts,teamStatusCounts={k:int(v) for k,v in status.items()},
                   methods=[dict(id=k,label=n,formula=f) for k,n,f in METHODS_INFO])
        with conn.cursor() as cur:
            cur.executemany("INSERT INTO ml.h2_allocation_slices(report_id,season,player_group,metrics) VALUES (%s,%s,%s,%s)",
                            [(report,year,group,Jsonb(v)) for (year,group),v in results.items()])
        updated = conn.execute("UPDATE ml.h2_allocation_reports SET document=%s WHERE id=%s AND document IS NULL",
                               (Jsonb(doc),report)).rowcount
        require(updated == 1, "R11 raporu yayımlanamadı.")
        return doc


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--comparison", required=True, type=uuid.UUID)
    parser.add_argument("--proof", type=Path)
    args = parser.parse_args()
    version = algorithm_version()
    report = uuid.uuid5(args.comparison, f"r11/{version}")
    print("R11",report,flush=True)
    with psycopg.connect(autocommit=True) as conn:
        doc = build(conn,args.comparison,report,version)
        pooled, = conn.execute("SELECT metrics FROM ml.h2_allocation_slices WHERE report_id=%s AND season=0 "
                               "AND player_group='all'",(report,)).fetchone()
    if args.proof:
        args.proof.write_text(json.dumps(dict(id=str(report), **doc, pooled=pooled),ensure_ascii=False,indent=2)+'\n')
    print(doc["summary"],doc["scope"],flush=True)


if __name__ == "__main__":
    main()

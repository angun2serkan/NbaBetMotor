"""Publish the R12 four-season paired ablation study only after all committed daily forecasts exist."""
import argparse
import json
from pathlib import Path
import uuid

import numpy as np
import psycopg
from psycopg.types.json import Jsonb

from archives import day_grid, load_source, read_variant, require
from metrics import append_model, condition_masks, empty_slices, population, projected
from study import COMPONENTS, DECISION_RULE, GROUPS, MODELS, ROLES, VARIANTS, YEARS, decisions

TITLE = "R12 · Sekiz bilgi grubunun dört modelde tahmine katkısı"


def contract(settings):
    require(settings["publicationVersion"] == "r12-paired-allocation-v1", "R12 yayın sürümü uyuşmuyor.")
    require(set(settings["featureColumns"]) == set(VARIANTS), "Özellik sürümleri değişti.")
    for group in GROUPS:
        pairs = {mode: [first, last] for mode, first, last in group.comparisons()}
        require(settings["pairs"][group.id] == pairs, "Karşılaştırma girdileri değişti.")
    expected = {"drop_"+g+"_"+c for g, parts in COMPONENTS.items() for c in parts}
    require(expected == {v["without"] for v in settings["components"].values()}, "Bileşen deneyleri değişti.")


def evaluate(conn, report, allocation, settings, work):
    contract(settings)
    frame, teams, common, sources, input_hashes = load_source(conn, work, allocation, settings["featureColumns"],
                                                             settings["minimumTrainingRows"])
    grid = day_grid(frame)
    scopes = population(frame, common)
    strata = condition_masks(frame)
    slices, hashes = empty_slices(scopes), {}
    for model in MODELS:
        predictions = {}
        hashes[model] = {}
        for variant in VARIANTS:
            forecast, hashes[model][variant] = read_variant(conn, report, model, variant, frame, grid)
            predictions[variant] = projected(forecast, frame, teams)
            require(not np.any(predictions[variant].fallback[common]), "Ortak kadrodaki bir oyuncu B2 yedeğine düştü.")
        append_model(slices, frame, scopes, strata, model, predictions)
        print(model, "tüm günler ve tahsisler doğrulandı", flush=True)
    pooled = slices[0, "all"]
    decisions_by_group = decisions(slices)
    selected = [g.label for g in GROUPS for d in decisions_by_group if d["groupId"] == g.id and d["status"] == "retain"]
    summary = (f"{pooled['commonPlayerGames']:,} ortak oyuncu-maçta sekiz grubun ekleme ve çıkarma katkısı ölçüldü. "
               f"B2 yedeğini içeren değerlendirme {pooled['eligiblePlayerGames']:,} oyuncu-maçı kapsadı.").replace(",", ".")
    summary += " R13 için tutulan gruplar " + ", ".join(selected) + "." if selected else " Tutma kuralını karşılayan grup bulunmadı."
    doc = dict(summary=summary, scope={k: v for k, v in pooled.items() if k not in ("rows", "components")},
               sources=dict(sources, allocationReportId=str(allocation)),
               models=[dict(id=k, label=v) for k, v in MODELS.items()], groups=[g.document() for g in GROUPS],
               settings={**settings, "decisionRule": DECISION_RULE, "expectedBandSeconds": 120,
                         "expectedBandReference": "allocated_b2", "breakdownPopulations": ["common", "operational"],
                         "budgetSeconds": 7200, "playerCapSeconds": 1440},
               decisions=decisions_by_group, verification=dict(inputSha256=input_hashes,
                    forecastMatrixSha256=hashes, days=len(grid), methods=len(MODELS),
                    variants=len(VARIANTS), packetCount=len(grid)*len(MODELS)*len(VARIANTS),
                    projectionCount=len(teams)*len(MODELS)*len(VARIANTS),
                    sliceCount=len(slices), primaryPairsPerSlice=len(pooled['rows']),
                    componentPairsPerSlice=len(pooled['components'])))
    doc["scope"].update(seasons=list(YEARS), firstScoredDate=str(frame.gameDate.min()), lastScoredDate=str(frame.gameDate.max()))
    return doc, slices


def proof(conn, report):
    doc = conn.execute("SELECT document FROM ml.h2_published_ablation_reports WHERE id=%s", (report,)).fetchone()[0]
    slices, components, conditions = [], [], []
    for year, role, v in conn.execute("""SELECT season,player_group,metrics FROM ml.h2_ablation_slices
                    WHERE report_id=%s ORDER BY season,player_group""", (report,)):
        # The file contains the primary pooled/four-season and role results; complete diagnostics remain in the DB.
        if role == "all" or year == 0:
            slices.append(dict(season=year, group=role, common=v["commonPlayerGames"], eligible=v["eligiblePlayerGames"],
                rows=[dict(model=r["model"], groupId=r["groupId"], mode=r["mode"], gain=r["common"]["gain"],
                           low95=r["common"]["low95"], high95=r["common"]["high95"],
                           operationalGain=r["operational"]["gain"]) for r in v["rows"]]))
        if year == 0 and role == "all":
            components = v["components"]
            for row in v["rows"]:
                selected = [item for item in row["breakdowns"] if item["kind"] == "condition"]
                if selected:
                    conditions.append(dict(groupId=row["groupId"], model=row["model"], mode=row["mode"],
                                           breakdowns=selected))
    return dict(id=str(report), summary=doc["summary"], scope=doc["scope"], sources=doc["sources"],
                decisions=doc["decisions"], verification=doc["verification"], results=slices,
                pooledComponents=components, pooledConditions=conditions)


def publish(conn, report, work):
    # Session lock serializes concurrent reductions while leaving training/progress readers unblocked.
    conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))", (str(report)+"/publish",))
    row = conn.execute("""SELECT source_allocation_id,settings,status,total_units,completed_units
                           FROM ml.h2_ablation_runs WHERE id=%s""", (report,)).fetchone()
    require(row is not None, "R12 koşusu bulunamadı.")
    allocation, settings, status, total, completed = row
    if status == "completed":
        require(conn.execute("SELECT count(*) FROM ml.h2_ablation_slices WHERE report_id=%s", (report,)).fetchone()[0]
                == len(ROLES)* (len(YEARS)+1), "Tamamlanmış R12 raporunda dilim eksik.")
        return
    count = conn.execute("SELECT count(*) FROM ml.h2_ablation_days WHERE run_id=%s", (report,)).fetchone()[0]
    require(status == "running" and count == completed == total, f"Günlük tahminler tamamlanmadı: {count}/{total}.")
    with conn.transaction():
        # All input bundles and immutable checkpoint payloads must close over exactly the same population.
        doc, slices = evaluate(conn, report, allocation, settings, work)
        require(total == doc["verification"]["packetCount"], "Beklenmeyen ek veya eksik günlük tahmin.")
        conn.execute("INSERT INTO ml.h2_ablation_reports(id,source_allocation_id,title,document) VALUES (%s,%s,%s,%s)",
                     (report, allocation, TITLE, Jsonb(doc)))
        with conn.cursor() as cur:
            cur.executemany("INSERT INTO ml.h2_ablation_slices(report_id,season,player_group,metrics) VALUES (%s,%s,%s,%s)",
                            [(report, y, g, Jsonb(v)) for (y, g), v in slices.items()])
        require(conn.execute("""UPDATE ml.h2_ablation_runs SET status='completed',updated_at=now()
                                WHERE id=%s AND completed_units=total_units AND status='running'""", (report,)).rowcount == 1,
                "R12 yayını sırasında koşunun durumu değişti.")


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--run", required=True, type=uuid.UUID)
    p.add_argument("--work", required=True, type=Path)
    p.add_argument("--proof", type=Path)
    args = p.parse_args()
    with psycopg.connect(autocommit=True) as conn:
        publish(conn, args.run, args.work)
        if args.proof:
            value = proof(conn, args.run)
            args.proof.write_text(json.dumps(value, indent=2, ensure_ascii=False, allow_nan=False) + "\n")
        print("R12 yayımlandı", args.run, flush=True)


if __name__ == "__main__":
    main()

"""Reduce sealed R13 candidates to chronological tuning policies and publish all 49 reports atomically."""
import argparse
import json
from pathlib import Path
import uuid

import numpy as np
import psycopg
from psycopg.types.json import Jsonb

from archives import load_source,read_candidate,require
from metrics import Prediction,breakdowns,measure,project
from selection import choose
from study import DESCRIPTIONS,FEATURE_SETS,MODELS,PRESETS,ROLES,YEARS,identity

TITLE = "R13 · Dört model, üç girdi kümesi ve geçmişe göre ayar seçimi"


def selected_metadata(timeline, choice_key, kind, parameters, candidates=None, model=None, feature_set=None):
    result = []
    for item in timeline:
        row = dict(item)
        selected = row.pop("selected")
        if kind == "preset":
            m,f,p = model,feature_set,selected
        else:
            m,f = selected.split("/")
            p = candidates[m,f][row["day"]]
        row.update(kind=kind,model=m,featureSet=f,preset=p,parameters=parameters[m][p])
        row["reasonText"] = ("Yeterli geçmiş doğrulama sonucu oluşmadığı için başlangıç seçimi kullanıldı."
                             if row["reason"] == "default_insufficient_history" else
                             "Önceki maç günlerinde en düşük ortalama mutlak hatayı veren seçenek kullanıldı.")
        result.append((row.pop("day"),choice_key,row))
    return result


def policies(frame,forecasts,support,settings):
    tuned,adaptive,selections,chosen_presets = {},{},[],{}
    policy = settings["selectionPolicy"]
    for model in MODELS:
        for feature_set in FEATURE_SETS:
            options = {p:forecasts[model,feature_set,p] for p in settings["presetOrder"]}
            tuned[model,feature_set],timeline,choices = choose(frame,options,support[feature_set],policy,"default")
            chosen_presets[model,feature_set] = choices
            selections.extend(selected_metadata(timeline,f"{model}/{feature_set}","preset",settings["presets"],
                                                model=model,feature_set=feature_set))
    eligible = np.ones(len(frame),dtype=bool)
    for model in MODELS:
        options = {f"{model}/{feature_set}":tuned[model,feature_set] for feature_set in FEATURE_SETS}
        adaptive[model],timeline,_ = choose(frame,options,eligible,policy,f"{model}/core")
        selections.extend(selected_metadata(timeline,f"{model}/adaptive","feature_set",settings["presets"],chosen_presets))
    options = {f"{model}/{feature_set}":tuned[model,feature_set] for model in MODELS for feature_set in FEATURE_SETS}
    global_prediction,timeline,_ = choose(frame,options,eligible,policy,"ridge/core")
    selections.extend(selected_metadata(timeline,"global","global",settings["presets"],chosen_presets))
    return tuned,adaptive,global_prediction,selections


def metric_row(meta,prediction,baseline,frame,mask,common,set_support,strata,diagnostics):
    row = dict(meta,common=measure(prediction,baseline,frame,mask & common),
               operational=measure(prediction,baseline,frame,mask),
               setCommon=measure(prediction,baseline,frame,mask & set_support))
    if diagnostics:
        row["breakdowns"] = [dict(kind=kind,id=code,label=label,
            common=measure(prediction,baseline,frame,mask & common & selection),
            operational=measure(prediction,baseline,frame,mask & selection)) for kind,code,label,selection in strata]
    else:
        row["breakdowns"] = []
    return row


def scope(frame,mask,common):
    return dict(eligiblePlayerGames=int(mask.sum()),commonPlayerGames=int((mask & common).sum()),
                eligibleGames=frame.gameId[mask].nunique(),commonGames=frame.gameId[mask & common].nunique(),
                eligibleTeamGames=frame.teamIndex[mask].nunique(),commonTeamGames=frame.teamIndex[mask & common].nunique())


def evaluate(conn,run,allocation,settings,work):
    frame,teams,support,common,input_hashes = load_source(conn,work,allocation,settings)
    forecasts,hashes = {},{}
    for model in MODELS:
        for feature_set in FEATURE_SETS:
            for preset in settings["presetOrder"]:
                raw,digest = read_candidate(conn,run,model,feature_set,preset,frame)
                forecasts[model,feature_set,preset] = project(raw,frame,teams)
                hashes[f"{model}/{feature_set}/{preset}"] = digest
        print(model,"aday tahminleri ve 120 dakika dağıtımı doğrulandı",flush=True)
    tuned,adaptive,global_prediction,selections = policies(frame,forecasts,support,settings)
    strata = breakdowns(frame)
    slices,candidate_slices = {},{}
    for year in (0,*YEARS):
        for role in ROLES:
            mask = np.ones(len(frame),dtype=bool)
            if year:
                mask &= frame.seasonEndYear.to_numpy() == year
            if role != "all":
                mask &= frame.group.to_numpy() == role
            values = dict(**scope(frame,mask,common),rows=[],adaptiveRows=[])
            for model in MODELS:
                for feature_set in FEATURE_SETS:
                    baseline = forecasts[model,feature_set,"default"]
                    for mode,prediction in (("default",baseline),("tuned",tuned[model,feature_set])):
                        meta = dict(id=identity(model,feature_set,mode),model=model,featureSet=feature_set,mode=mode,
                                    preset="default" if mode == "default" else None)
                        row = metric_row(meta,prediction,baseline,frame,mask,common,support[feature_set],strata,True)
                        values["rows"].append(row)
                    for preset in settings["presetOrder"]:
                        meta = dict(id=identity(model,feature_set,preset),model=model,featureSet=feature_set,mode="candidate",preset=preset)
                        row = metric_row(meta,forecasts[model,feature_set,preset],baseline,frame,mask,common,
                                         support[feature_set],strata,False)
                        candidate_slices.setdefault((model,feature_set,preset),{})[year,role] = dict(**scope(frame,mask,common),
                            rows=[row],adaptiveRows=[],**{"global":None})
                meta = dict(id=f"{model}/adaptive",model=model,featureSet="adaptive",mode="adaptive",preset=None)
                values["adaptiveRows"].append(metric_row(meta,adaptive[model],forecasts[model,"core","default"],frame,mask,common,common,strata,True))
            meta = dict(id="global",model="adaptive",featureSet="adaptive",mode="global",preset=None)
            values["global"] = metric_row(meta,global_prediction,forecasts["ridge","core","default"],frame,mask,common,common,strata,True)
            slices[year,role] = values
    pooled = slices[0,"all"]
    tuned_rows = [r for r in pooled["rows"] if r["mode"] == "tuned"]
    best = min(tuned_rows,key=lambda row:row["operational"]["allocatedMae"])
    runner_up = sorted(tuned_rows,key=lambda row:row["operational"]["allocatedMae"])[1]
    m = best["operational"]
    runner_comparison = measure(tuned[best["model"],best["featureSet"]],
        tuned[runner_up["model"],runner_up["featureSet"]],frame,np.ones(len(frame),dtype=bool))
    reason = (f"Dört sezonun tüm adaylarında en düşük ortalama hata {MODELS[best['model']]} ve {FEATURE_SETS[best['featureSet']]} girdi kümesinde ölçüldü. "
              "Bu seçim geliştirme kapsamının sonucudur. Her maç günü yalnız geçmişten seçim yapan ortak yöntem ayrıca ölçüldü.")
    times = conn.execute("""SELECT model,feature_set,preset,count(*),sum(elapsed_ms),avg(elapsed_ms)::float8
        FROM ml.h2_tuning_days WHERE run_id=%s GROUP BY model,feature_set,preset ORDER BY model,feature_set,preset""",(run,)).fetchall()
    runtime = [dict(model=m,featureSet=f,preset=p,days=int(n),totalElapsedMs=float(total),meanElapsedMs=float(avg))
               for m,f,p,n,total,avg in times]
    doc = dict(summary=f"Üç girdi kümesinde dört modelin üçer ayarı, yalnız önceki günlere göre seçildi. {reason}",
        scope=dict(**scope(frame,np.ones(len(frame),dtype=bool),common),seasons=list(YEARS),
                   firstScoredDate=str(frame.gameDate.min()),lastScoredDate=str(frame.gameDate.max())),
        models=[dict(id=k,label=v) for k,v in MODELS.items()],
        featureSets=[dict(id=k,label=v,description=DESCRIPTIONS[k]+f" {len(settings['featureColumns'][k])} girdi sütunu.") for k,v in FEATURE_SETS.items()],
        presets=[dict(id=k,label=v) for k,v in PRESETS.items()],
        runtime=runtime,runtimeDescription="Günlük eğitim ve ham tahmin süreleri, sekiz paralel işin aynı makineyi kullandığı koşuda ölçüldü. Rapor hesaplama ve ayar seçimi süreleri dahil değildir.",
        settings=dict(settings,parameterSets=settings["presets"],expectedBandReference="allocated_b2",expectedBandSeconds=120,
                      selectionRule="Ayar seçimi için aynı sezonun önceki günlerinde en az beş geçerli doğrulama günü ve 100 ortak öğrenilmiş oyuncu-maç gerekir. En düşük dağıtım sonrası ortalama mutlak hata seçilir. Eşitlikte başlangıç, orta, esnek sırası kullanılır. Girdi kümesi ve model seçimi önceki günlerdeki tüm adayları kapsayan hata ile yapılır.",
                      playerCapSeconds=1440,budgetSeconds=7200),sources=dict(settings["sources"]),
        recommendation=dict(model=best["model"],featureSet=best["featureSet"],mae=m["allocatedMae"],b2Mae=m["b2Mae"],
                            gainVsB2=m["gainVsB2"],low95VsB2=m["low95VsB2"],high95VsB2=m["high95VsB2"],
                            runnerUpModel=runner_up["model"],runnerUpFeatureSet=runner_up["featureSet"],
                            gainVsRunnerUp=runner_comparison["gainVsDefault"],
                            low95VsRunnerUp=runner_comparison["low95VsDefault"],
                            high95VsRunnerUp=runner_comparison["high95VsDefault"],reason=reason),
        globalPolicyDescription="Her maç gününde, aynı sezonun önceki günlerindeki B2 dahil tüm adayların hatasına göre model, girdi kümesi ve ayar seçilir. Yeterli doğrulama gününe ulaşılana kadar Ridge çekirdek başlangıç ayarı kullanılır.",
        verification=dict(inputSha256=input_hashes,forecastMatrixSha256=hashes,packetCount=len(hashes)*frame.gameDate.nunique(),
                          candidateCount=len(hashes),selectionCount=len(selections),sliceCount=len(slices),
                          projectionCount=len(hashes)*len(teams)))
    return doc,slices,candidate_slices,selections


def reports(run,doc,slices,candidates):
    yield run,"comparison",None,None,None,TITLE,dict(doc,kind="comparison"),slices
    for (model,feature_set,preset),metrics in candidates.items():
        title=f"R13 · {MODELS[model]} · {FEATURE_SETS[feature_set]} · {PRESETS[preset]} ayarı"
        child=dict(doc,kind="candidate",scopeModel=model,scopeFeatureSet=feature_set,scopePreset=preset,mainReportId=str(run),
                   summary="Önceden kaydedilmiş sabit ayarın günlük tahminleri ve aynı oyuncu-maçlardaki B2 karşılaştırması.")
        yield uuid.uuid5(run,f"candidate/{model}/{feature_set}/{preset}"),"candidate",model,feature_set,preset,title,child,metrics
    for model in MODELS:
        for feature_set in FEATURE_SETS:
            metrics = {key:dict(value,rows=[r for r in value["rows"] if r["model"] == model and r["featureSet"] == feature_set],
                                adaptiveRows=[],**{"global":None}) for key,value in slices.items()}
            title=f"R13 · {MODELS[model]} · {FEATURE_SETS[feature_set]} · Geçmişe göre ayar seçimi"
            child=dict(doc,kind="tuned",scopeModel=model,scopeFeatureSet=feature_set,mainReportId=str(run),
                       summary="Günlük ayar seçimi yalnız daha önceki günlerde kaydedilmiş, 120 dakikaya dağıtılmış tahmin hatalarını kullanır.")
            yield uuid.uuid5(run,f"tuned/{model}/{feature_set}"),"tuned",model,feature_set,None,title,child,metrics


def publish(conn,run,work):
    conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",(str(run)+"/publish",))
    row=conn.execute("""SELECT source_allocation_id,settings,status,completed_units,total_units
                        FROM ml.h2_tuning_runs WHERE id=%s""",(run,)).fetchone()
    require(row is not None,"R13 koşusu bulunamadı.")
    allocation,settings,status,completed,total=row
    if status == "completed":
        require(conn.execute("SELECT count(*) FROM ml.h2_tuning_reports WHERE run_id=%s",(run,)).fetchone()[0] == 49,
                "Tamamlanmış R13 raporları eksik.")
        return
    count=conn.execute("SELECT count(*) FROM ml.h2_tuning_days WHERE run_id=%s",(run,)).fetchone()[0]
    require(status == "running" and count == completed == total,f"R13 günlük tahminler tamamlanmadı: {count}/{total}.")
    with conn.transaction():
        doc,slices,candidates,selections=evaluate(conn,run,allocation,settings,work)
        require(total == doc["verification"]["packetCount"],"R13 günlük tahmin sayısı farklı.")
        count_reports=0
        for report_id,kind,model,feature_set,preset,title,document,metrics in reports(run,doc,slices,candidates):
            conn.execute("""INSERT INTO ml.h2_tuning_reports(id,run_id,kind,model,feature_set,preset,title,document)
                VALUES(%s,%s,%s,%s,%s,%s,%s,%s)""",(report_id,run,kind,model,feature_set,preset,title,Jsonb(document)))
            with conn.cursor() as cur:
                cur.executemany("INSERT INTO ml.h2_tuning_slices(report_id,season,player_group,metrics) VALUES (%s,%s,%s,%s)",
                                [(report_id,y,g,Jsonb(v)) for (y,g),v in metrics.items()])
            count_reports += 1
        require(count_reports == 49,"R13 rapor sayısı eksik.")
        with conn.cursor() as cur:
            cur.executemany("INSERT INTO ml.h2_tuning_selections(run_id,day,choice_key,selection) VALUES (%s,%s,%s,%s)",
                            [(run,day,key,Jsonb(value)) for day,key,value in selections])
        require(conn.execute("""UPDATE ml.h2_tuning_runs SET status='completed',updated_at=now()
            WHERE id=%s AND completed_units=total_units AND status='running'""",(run,)).rowcount == 1,"R13 yayın durumu değişti.")


def proof(conn,run):
    doc=conn.execute("SELECT document FROM ml.h2_tuning_reports WHERE id=%s",(run,)).fetchone()[0]
    rows=conn.execute("SELECT season,player_group,metrics FROM ml.h2_tuning_slices WHERE report_id=%s",(run,)).fetchall()
    def brief(row):
        return {key:value for key,value in row.items() if key != "breakdowns"} if row is not None else None
    results=[]
    diagnostics=[]
    for year,role,metrics in rows:
        if year == 0 or role == "all":
            results.append(dict(season=year,group=role,
                **{key:value for key,value in metrics.items() if key not in ("rows","adaptiveRows","global")},
                rows=[brief(row) for row in metrics["rows"]],adaptiveRows=[brief(row) for row in metrics["adaptiveRows"]],
                **{"global":brief(metrics["global"])}))
        if year == 0 and role == "all":
            for row in metrics["rows"] + metrics["adaptiveRows"] + [metrics["global"]]:
                if row["mode"] != "default":
                    diagnostics.append({key:row[key] for key in ("id","model","featureSet","mode","breakdowns")})
    candidates=[]
    for model,features,preset,year,metrics in conn.execute("""
        SELECT r.model,r.feature_set,r.preset,s.season,s.metrics FROM ml.h2_tuning_reports r
        JOIN ml.h2_tuning_slices s ON s.report_id=r.id WHERE r.run_id=%s AND r.kind='candidate'
        AND s.player_group='all' ORDER BY r.model,r.feature_set,r.preset,s.season
        """,(run,)):
        candidates.append(dict(model=model,featureSet=features,preset=preset,season=year,metrics=brief(metrics["rows"][0])))
    return dict(runId=str(run),summary=doc["summary"],scope=doc["scope"],recommendation=doc["recommendation"],
                verification=doc["verification"],sources=doc["sources"],
                results=results,pooledDiagnostics=diagnostics,fixedCandidates=candidates)


def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("--run",required=True,type=uuid.UUID)
    p.add_argument("--work",required=True,type=Path)
    p.add_argument("--proof",type=Path)
    args=p.parse_args()
    with psycopg.connect(autocommit=True) as conn:
        publish(conn,args.run,args.work)
        if args.proof:
            args.proof.write_text(json.dumps(proof(conn,args.run),ensure_ascii=False,indent=2,allow_nan=False)+"\n")
    print("R13 yayımlandı",args.run,flush=True)


if __name__ == "__main__":
    main()

"""Publish the frozen R14 point, role, hurdle and coherent team distributions.

Forecasts and the before-date selection ledger are persisted in one transaction
before any label from that NBA date enters correction/calibration state.
"""
import argparse
from hashlib import sha256
import json
from pathlib import Path
import time
import uuid
import zlib

import numpy as np
import psycopg
from psycopg.types.json import Jsonb

from archives import load,core_reference,packets,project,require
from calibration import GroupCorrection
from metrics import summary
from scenarios import JointState
from study import catalog,JOINT_BASES,METHODS,MODELS,SCENARIO_COUNT,SETTINGS,TRAINED,YEARS

TITLE = "R14 · Rol, oynama olasılığı ve ortak takım senaryoları"
VERSION = "r14-role-hurdle-publication-v1"
COLUMNS = ("run_id","source_usage_id","model","method_id","row_id","raw","allocated","fallback",
    "probability","conditional_mean","expected_seconds","median_seconds","p10_seconds","p90_seconds",
    "aux_supported","scenario_supported","scenario_count")


def code_hash():
    digest = sha256()
    for name in ("study.py","archives.py","calibration.py","scenarios.py","metrics.py","publish.py"):
        digest.update(Path(__file__).with_name(name).read_bytes())
    return digest.hexdigest()


def empty_aux(values,stage):
    n = len(values["raw"])
    values.update({key:np.full(n,np.nan) for key in ("probability","positive_mean","expected","median","p10","p90")})
    values.update(aux_supported=np.zeros(n,dtype=bool),scenario_supported=np.zeros(n,dtype=bool),
                  scenario_count=np.zeros(n,dtype=np.int16),auxiliaryStage=stage,scenario_teams=0)
    return values


def clone_point(values,stage):
    return empty_aux({k:v.copy() if isinstance(v,np.ndarray) else list(v) for k,v in values.items()
                      if k in ("text","raw","allocated","fallback")},stage)


def save_day(conn,run,usage,model,day,members,values,notes,scenario_rows,existing=None):
    if existing is None:
        existing = conn.execute("""SELECT count(*) FROM ml.h2_hurdle_rows f JOIN ml.h2_usage_rows b
        ON b.run_id=f.source_usage_id AND b.row_id=f.row_id
        WHERE f.run_id=%s AND f.model=%s AND b.day=%s""",(run,model,day)).fetchone()[0]
    expected = len(members)*len(METHODS)
    require(existing in (0,expected),"Partial derived NBA day checkpoint")
    if existing:
        return
    with conn.transaction(),conn.cursor() as cursor:
        with cursor.copy(f"COPY ml.h2_hurdle_rows({','.join(COLUMNS)}) FROM STDIN") as writer:
            for method,v in values.items():
                for i in members:
                    auxiliaries = [float(v[key][i]) if np.isfinite(v[key][i]) else None
                                   for key in ("probability","positive_mean","expected","median","p10","p90")]
                    writer.write_row((run,usage,model,method,int(i),v["text"][i],int(v["allocated"][i]),
                        bool(v["fallback"][i]),*auxiliaries,bool(v["aux_supported"][i]),
                        bool(v["scenario_supported"][i]),int(v["scenario_count"][i])))
        with cursor.copy("COPY ml.h2_hurdle_calibration(run_id,model,method_id,day,document) FROM STDIN") as writer:
            for method,note in notes.items():
                writer.write_row((run,model,method,day,Jsonb(note)))
        with cursor.copy("""COPY ml.h2_hurdle_scenarios
                (run_id,model,method_id,game_id,team_id,player_ids,scenario_count,payload,metadata) FROM STDIN""") as writer:
            for method,game,team,ids,draws,meta in scenario_rows:
                writer.write_row((run,model,method,int(game),int(team),list(map(int,ids)),len(draws),
                                  zlib.compress(draws.tobytes(),1),Jsonb(meta)))


def derive_model(conn,run,root,frame,source,model):
    players = frame.playerId.to_numpy()
    means = frame.usagePastMean.to_numpy()
    actual = frame.actualH2Seconds.to_numpy(dtype=float)
    teams = list(frame.groupby(["gameId","teamSeasonId"],sort=False).indices.values())
    core = core_reference(conn,source["usage"],model,len(frame))
    values = {"single_core":empty_aux(core,"unsupported")}
    trained = packets(conn,run,model,frame)
    projection = lambda raw,indices=None,groups=None: project(raw,players if indices is None else players[indices],
        teams if groups is None else groups,source["b2"] if indices is None else source["b2"][indices],
        source["b2_exact"] if indices is None else [source["b2_exact"][i] for i in indices],
        source["b2_allocated"] if indices is None else source["b2_allocated"][indices])
    for method in TRAINED:
        values[method] = empty_aux(projection(trained[method]["prediction"]),
                                  "raw_model" if method.startswith("hurdle") else "unsupported")
        if method.startswith("hurdle"):
            p,mu = trained[method]["probability"],trained[method]["positive_mean"]
            values[method].update(probability=p,positive_mean=mu,expected=p*mu,
                                 aux_supported=np.isfinite(p)&np.isfinite(mu))
    values["group_corrected"] = clone_point(values["single_role"],"unsupported")
    for method,base in JOINT_BASES.items():
        values[method] = clone_point(values[base],"joint_postallocation")
    timeline = source["training_metadata"]
    existing_days = dict(conn.execute("""SELECT b.day::text,count(*) FROM ml.h2_hurdle_rows f JOIN ml.h2_usage_rows b
        ON b.run_id=f.source_usage_id AND b.row_id=f.row_id WHERE f.run_id=%s AND f.model=%s
        GROUP BY b.day""",(run,model)).fetchall()) if conn is not None else {}
    # Support and selections reset at the season boundary, matching training.
    for year,season in frame.groupby("seasonEndYear",sort=True):
        correction = GroupCorrection()
        joint = {method:JointState() for method in JOINT_BASES}
        for day,today in season.groupby("gameDate",sort=True):
            members = today.index.to_numpy()
            local_teams = list(today.reset_index(drop=True).groupby(["gameId","teamSeasonId"],sort=False).indices.values())
            full_teams = [members[i] for i in local_teams]
            raw = values["single_role"]["raw"][members]
            fallback = values["single_role"]["fallback"][members]
            candidates,chosen,cnote = correction.before(raw,means[members],fallback)
            allocated_candidates = {}
            for key,candidate in candidates.items():
                result = projection(np.where(fallback,np.nan,candidate),members,local_teams)
                allocated_candidates[key] = result["allocated"]
                if key==chosen:
                    values["group_corrected"]["raw"][members] = candidate
                    values["group_corrected"]["allocated"][members] = result["allocated"]
                    for j,i in enumerate(members):
                        # Preserve original exact B2 rather than round-tripping a fallback float.
                        values["group_corrected"]["text"][i] = source["b2_text"][i] if fallback[j] else result["text"][j]
            metadata = timeline[f"{model}/{day}"]
            common = dict(season=int(year),trainLastDay=metadata["trainLastDay"],trainPlayers=metadata["trainingCount"],
                          positiveTrainLastDay=metadata["positiveTrainLastDay"],positiveTrainPlayers=metadata["positiveCount"],
                          selectedSettings=metadata)
            notes = {method:dict(common,calibrationLastDay=None,calibrationPlayers=0,
                                 auxiliaryStage=values[method]["auxiliaryStage"]) for method in METHODS}
            notes["group_corrected"].update(calibrationLastDay=cnote["lastObservedDay"],
                                           calibrationPlayers=cnote["players"],correction=cnote)
            scenario_rows,updates = [],{}
            for method,base in JOINT_BASES.items():
                state = joint[method]
                frozen = state.before()
                jnote = frozen[2]
                notes[method].update(calibrationLastDay=jnote["lastObservedDay"],
                                    calibrationPlayers=jnote["probability"]["players"],joint=jnote)
                observed_teams,scale_summaries = [],[]
                for team_members in full_teams:
                    game,team = int(frame.gameId.iat[team_members[0]]),int(frame.teamSeasonId.iat[team_members[0]])
                    ids = players[team_members]
                    p = values[base]["probability"][team_members]
                    mu = values[base]["positive_mean"][team_members]
                    margin = float(frame.margin.iat[team_members[0]])
                    generated = state.team((year,model,method,game,team),ids,p,mu,means[team_members],margin,frozen)
                    if generated is not None:
                        s = generated["summary"]
                        v = values[method]
                        for field,key in (("probability","probability"),("positive_mean","positive_mean"),("expected","expected"),
                                          ("median","median"),("p10","p10"),("p90","p90")):
                            v[field][team_members] = s[key]
                        v["raw"][team_members] = s["expected"]
                        v["allocated"][team_members] = projection(s["expected"],team_members,[np.arange(len(ids))])["allocated"]
                        v["fallback"][team_members] = False
                        v["aux_supported"][team_members] = np.isfinite(s["positive_mean"])
                        v["scenario_supported"][team_members] = True
                        v["scenario_count"][team_members] = SCENARIO_COUNT
                        v["scenario_teams"] += 1
                        for j,i in enumerate(team_members):
                            v["text"][i] = str(float(s["expected"][j]))
                        scenario_rows.append((method,game,team,ids,generated["draws"],
                            dict(dtype="uint16_le",shape=list(generated["draws"].shape),compression="zlib",
                                 selectedScale=jnote["scale"]["selectedScale"],context=generated["context"],
                                 contextTeams=generated["contextTeams"],lastObservedDay=jnote["lastObservedDay"],
                                 candidateIntervals=[dict(scale=scale,p10=item["p10"].tolist(),p90=item["p90"].tolist())
                                    for scale,item in zip(SETTINGS["residualScales"],generated["candidates"],strict=True)])))
                        scale_summaries.append((generated["candidates"],actual[team_members]))
                    observed_teams.append(dict(player_ids=ids,probability=p,positive_mean=mu,means=means[team_members],
                                               margin=margin,actual=actual[team_members]))
                updates[method] = observed_teams,scale_summaries
            # Date forecasts and exact before-date choice evidence become durable together.
            save_day(conn,run,source["usage"],model,day,members,values,notes,scenario_rows,existing_days.get(day,0))
            # Current outcomes may enter future-date states only after the forecast transaction.
            correction.observe(day,allocated_candidates,raw,actual[members],means[members],fallback)
            for method,base in JOINT_BASES.items():
                observed_teams,scale_summaries = updates[method]
                joint[method].observe(day,observed_teams,values[base]["probability"][members],actual[members],scale_summaries)
        print(f"R14b yayın {model} {year}: {len(season)} oyuncu-maç tamamlandı",flush=True)
    return [summary(frame,values[s["methodId"]],values["single_core"]["allocated"],s)
            for s in catalog() if s["model"]==model]


def document(frame,sources,settings,digest):
    by_model = []
    for model,label in MODELS.items():
        choices = sorted([s for s in sources if s["model"]==model],key=lambda s:s["maeSeconds"])
        best = choices[0]
        reference = next(s for s in choices if s["methodId"]=="single_core")
        by_model.append(dict(model=model,label=label,bestSourceId=best["sourceId"],bestMethodId=best["methodId"],
                             bestLabel=best["label"],maeSeconds=best["maeSeconds"],referenceMaeSeconds=reference["maeSeconds"],
                             deltaMaeSeconds=best["deltaMaeSeconds"],delta95=best["delta95"]))
    winner = min(sources,key=lambda s:s["maeSeconds"])
    conclusions=[]
    for title,eligible in (("Göreli rol eklenen tek aşamalı",[s for s in sources if s["methodId"]=="single_role"]),
                           ("İki aşamalı",[s for s in sources if s["kind"]=="hurdle"]),
                           ("Ortak senaryo",[s for s in sources if s["kind"]=="joint"])):
        best=min(eligible,key=lambda s:s["maeSeconds"])
        ci=best["delta95"]
        evidence=("hata azalmasının aralığı sıfırın altında" if ci["upper"]<0 else
                  "hata artışının aralığı sıfırın üstünde" if ci["lower"]>0 else "fark aralığı sıfırı içeriyor")
        conclusions.append(f"{title} adaylar arasında en düşük MAE {best['label']} yöntemindedir: "
            f"{best['maeSeconds']/60:.2f} dk; kendi çekirdek referansına göre {best['deltaMaeSeconds']:+.2f} sn "
            f"(%95 aralık {ci['lower']:+.2f}..{ci['upper']:+.2f}); {evidence}.")
    supported=[(s,g) for s in sources if s["methodId"]!="single_core" for g in s["groups"]
               if g["grouping"]=="minutes" and g["key"]!="-1" and g["players"]>=1000]
    if supported:
        s,g=min(supported,key=lambda item:item[1]["deltaMaeSeconds"])
        conclusions.append(f"En az 1.000 örnekli geçmiş süre grupları içinde gözlenen en büyük hata azalması "
            f"{s['label']} / {g['label']} grubundadır: {g['deltaMaeSeconds']:+.2f} sn ({g['players']:,} oyuncu-maç). "
            "Bu çok sayıda grup arasından sonradan seçilen betimsel bulgudur.")
    paragraph = (f"Aynı {len(frame):,} oyuncu-maç üzerinde, takım başına 120 dakika dağıtımı sonrasında en düşük ortalama mutlak hata "
        f"{winner['label']} yönteminde {winner['maeSeconds']/60:.2f} dakikadır. "
        "Her ailenin karşılaştırması kendi R13 çekirdek referansına göre yapılır; negatif fark iyileşmedir. "
        "Seçimler yalnız önceki günlerdeki hatalarla yapılmıştır. Ortak takım senaryolarının olasılık ve aralıkları "
        "120 dakikayı sağlayan aynı dağılımdan hesaplanır; desteklenmeyen satırlar olasılık/aralık başarısına katılmaz. "
        "Bunlar geçmiş sezonlarda araştırma sonuçlarıdır; gelecekte aynı iyileşmeyi garanti etmez. "+" ".join(conclusions))
    baseline = next(s for s in sources if s["model"]==winner["model"] and s["methodId"]=="single_core")
    return dict(defaultSourceId=winner["sourceId"],compareSourceId=baseline["sourceId"],summary=paragraph,scope=dict(eligiblePlayerGames=len(frame),eligibleGames=int(frame.gameId.nunique()),
        eligibleTeamGames=int(frame.groupby(["gameId","teamSeasonId"]).ngroups),seasons=list(YEARS),
        firstScoredDate=str(frame.gameDate.min()),lastScoredDate=str(frame.gameDate.max()),sourceCount=40,
        sources=40,historyWindows=[0,5,10,20]),settings=dict(settings,**SETTINGS,codeHash=digest,version=VERSION,
        defaultSourceId=winner["sourceId"],defaultStage="allocated",defaultWindow=0,defaultWidthMinutes=8,
        primaryMetric="H2 MAE after 120 player-minute team projection",
        classificationRule="Probability metrics count genuine finite model probabilities separately from positive-mean support.",
        quantileRule="Empirical P10/median/P90 and expected seconds use the identical archived joint draws. The median is marginal and need not sum to120 minutes.",
        attributionRule="Single-role minus core isolates role inputs; group-corrected minus single-role tests prior-only error correction; matched core/role hurdle and joint comparisons distinguish role from structure.",
        inferenceRule="Paired 95% intervals cluster by game; exploratory comparisons are not corrected for multiplicity.",
        deploymentRule="This study does not silently replace the live production model."),
        results=dict(sources=sources,byModel=by_model,bestSourceId=winner["sourceId"],paragraph=paragraph,conclusions=conclusions),
        verification=dict(codeHash=digest,forecastRecords=40*len(frame),methods=10,modelFamilies=4))


def publish(conn,root,run,proof=None):
    conn.execute("SELECT pg_advisory_lock(hashtextextended(%s,0))",("hurdle-publication/"+str(run),))
    frame,source = load(conn,root,run)
    expected = len(frame.gameDate.unique())*len(MODELS)*len(TRAINED)
    count = conn.execute("SELECT count(*) FROM ml.h2_hurdle_days WHERE run_id=%s",(run,)).fetchone()[0]
    require(count==expected,"All frozen daily training packets are required before publication")
    digest = code_hash()
    existing = conn.execute("SELECT document FROM ml.h2_hurdle_reports WHERE id=%s",(run,)).fetchone()
    if existing:
        require(existing[0]["verification"]["codeHash"]==digest,"Publication source changed after sealing")
        if proof:
            proof.write_text(json.dumps(dict(id=str(run),**existing[0]),indent=2,ensure_ascii=False)+"\n")
        return run
    with conn.transaction():
        for source_info in catalog():
            meta = dict(stages=["raw","allocated"],auxiliaryStage=source_info["auxiliaryStage"],kind=source_info["kind"],
                        key=source_info["key"],version=VERSION,publicationCodeHash=digest,trainingMetadataSha256=source["metadata_hash"])
            old = conn.execute("SELECT metadata FROM ml.h2_hurdle_methods WHERE run_id=%s AND source_id=%s",
                               (run,source_info["sourceId"])).fetchone()
            require(old is None or old[0].get("publicationCodeHash")==digest and old[0].get("trainingMetadataSha256")==source["metadata_hash"],"Derived checkpoint code hash differs")
            conn.execute("""INSERT INTO ml.h2_hurdle_methods(run_id,source_id,model,method_id,label,metadata)
                VALUES(%s,%s,%s,%s,%s,%s) ON CONFLICT DO NOTHING""",
                (run,source_info["sourceId"],source_info["model"],source_info["methodId"],source_info["label"],Jsonb(meta)))
    conn.execute("""UPDATE ml.h2_hurdle_runs SET status='running',updated_at=now(),
        unit_label='Eğitim tamamlandı · raporlar ve senaryolar hazırlanıyor' WHERE id=%s""",(run,))
    results = []
    for model in MODELS:
        results.extend(derive_model(conn,run,root,frame,source,model))
    report = document(frame,results,source["settings"],digest)
    report["sourceUsageId"],report["sourceTuningId"] = str(source["usage"]),str(source["tuning"])
    report["verification"].update(trainingMetadataSha256=source["metadata_hash"],derivedInputSha256=source["settings"]["inputSha256"])
    with conn.transaction():
        require(conn.execute("SELECT count(*) FROM ml.h2_hurdle_rows WHERE run_id=%s",(run,)).fetchone()[0]==40*len(frame),
                "Published forecast row count incomplete")
        invalid = conn.execute("""SELECT count(*) FROM (SELECT f.model,f.method_id,b.game_id,b.team_id,
                sum(f.allocated) seconds FROM ml.h2_hurdle_rows f JOIN ml.h2_usage_rows b
                ON b.run_id=f.source_usage_id AND b.row_id=f.row_id WHERE f.run_id=%s
                GROUP BY f.model,f.method_id,b.game_id,b.team_id) a WHERE seconds<>7200""",(run,)).fetchone()[0]
        require(invalid==0,"Published point budget violation")
        conn.execute("INSERT INTO ml.h2_hurdle_reports(id,run_id,title,document) VALUES(%s,%s,%s,%s)",
                     (run,run,TITLE,Jsonb(report)))
        for result in results:
            child = dict(report,scopeModel=result["model"],scopeMethodId=result["methodId"],defaultSourceId=result["sourceId"],
                         selectedResult=result)
            baseline = next(s for s in results if s["model"]==result["model"] and s["methodId"]=="single_core")
            child["compareSourceId"] = baseline["sourceId"]
            child["summary"] = (f"{result['label']} yöntemi {result['players']:,} oyuncu-maçta sınanmıştır. "
                f"Takım dağıtımı sonrası MAE {result['maeSeconds']/60:.2f} dakika; kendi R13 çekirdek referansına göre fark "
                f"{result['deltaMaeSeconds']:+.2f} saniyedir (negatif değer iyileşmedir; %95 aralık "
                f"{result['delta95']['lower']:+.2f}..{result['delta95']['upper']:+.2f} sn). "
                "Yöntem ve destek bilgileri aşağıdaki karşılaştırma, süre grupları ve olasılık bölümünde incelenebilir.")
            child["settings"] = dict(report["settings"],defaultSourceId=result["sourceId"])
            report_id = uuid.uuid5(run,result["key"])
            conn.execute("INSERT INTO ml.h2_hurdle_reports(id,run_id,title,document) VALUES(%s,%s,%s,%s)",
                         (report_id,run,"R14 · "+result["label"],Jsonb(child)))
        conn.execute("UPDATE ml.h2_hurdle_runs SET status='completed',completed_units=total_units,updated_at=now() WHERE id=%s",(run,))
    if proof:
        proof.write_text(json.dumps(dict(id=str(run),**report),indent=2,ensure_ascii=False)+"\n")
    print(f"R14b {run}: 40 kaynak ve41 rapor yayımlandı.",flush=True)
    return run


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--workspace",type=Path,required=True)
    parser.add_argument("--run-id",type=uuid.UUID,required=True)
    parser.add_argument("--proof",type=Path)
    args = parser.parse_args()
    with psycopg.connect(autocommit=True) as conn:
        try:
            publish(conn,args.workspace,args.run_id,args.proof)
        except BaseException:
            # Day/model checkpoints remain available for an identical-code resume.
            try:
                conn.execute("UPDATE ml.h2_hurdle_runs SET status='failed',updated_at=now() WHERE id=%s AND status<>'completed'",(args.run_id,))
            except Exception:
                pass
            raise


if __name__=="__main__":
    main()

"""Pinned report lineage and human-readable archived forecast catalog."""
import uuid

TUNING = uuid.UUID("ca7dd542-9935-51ab-ac00-7497291d741a")
OLD = uuid.UUID("2d34697e-114e-40e7-bc27-d60c0133bca5")
MODELS = ("ridge","random_forest","catboost","ebm")
MODEL_NAMES = dict(zip(MODELS,("Ridge","Random Forest","CatBoost","EBM")))
SETS = {"core":"Çekirdek","selected":"Seçilmiş","wide":"Geniş"}
PRESETS = {"default":"Başlangıç","balanced":"Orta","flexible":"Esnek"}
STEPS = {
    "R04": {"history":"Geçmiş ve rol","h1":"Güncel H1 dahil"},
    "R05": {"base":"Geçmiş, rol ve H1","trend":"Süre trendi dahil","context":"Kadro koşulu dahil","transfer":"Transfer dahil"},
    "R06": {"base":"Rol ve H1","deviation":"Kişisel H1 sapması dahil","quarters":"Q1/Q2 süre farkı dahil"},
    "R07": {"base":"Faul bilgisi olmadan","linear":"Toplam faul","categories":"Faul düzeyleri","quarters":"Çeyrek faul farkı dahil"},
    "R08": {"base":"Üretim bilgisi olmadan","raw":"Ham H1 üretimi","deviation":"Kişisel üretim sapmaları",
            "combined":"Ham üretim ve sapmalar","shooting":"Şut üretimi","handling":"Top kullanımı",
            "rebounds":"Ribaund","defense":"Savunma"},
    "R09": {"base":"R08 ham üretim","margin":"Devre farkı dahil","role_margin":"Fark ve rol etkileşimleri","q4":"Geçmiş Q4 dahil"},
}


def variant_label(key):
    groups = {"h1":"Güncel H1","trend":"Trend, kadro ve transfer","quarters":"H1 sapması ve çeyrek süreleri",
              "fouls":"Fauller","production":"Ham üretim","deviations":"Kişisel üretim sapmaları",
              "margin":"Devre farkı ve rol","q4":"Geçmiş Q4"}
    if key in ("history","base","full"):
        return {"history":"Geçmiş ve rol","base":"Geçmiş, rol ve H1","full":"Tam girdi"}[key]
    action,name = key.split("_",1)
    if name in groups:
        return ("Ekleme" if action == "add" else "Çıkarma") + " · " + groups[name]
    labels = {"trend_slope":"Süre eğimleri","trend_absence":"Öncelikli oyuncunun yokluğu","trend_transfer":"Yeni takım geçmişi",
              "quarters_deviation":"Kişisel H1 sapması","quarters_split":"Q2−Q1 süre farkı",
              "fouls_burden":"Faul düzeyi","fouls_split":"Q2−Q1 faul farkı",
              "production_shooting":"Şut","production_handling":"Top kullanımı",
              "production_rebounds":"Ribaund","production_defense":"Savunma"}
    return "Bileşen çıkarma · "+labels[name]


def source_metadata(conn):
    tuning = conn.execute("SELECT settings,source_ablation_id,source_allocation_id FROM ml.h2_tuning_runs WHERE id=%s AND status='completed'",
                          (TUNING,)).fetchone()
    if tuning is None:
        raise ValueError("Tamamlanmış R13 gerekli.")
    settings,ablation,allocation = tuning
    comparison = uuid.UUID(settings["sources"]["comparisonRunId"])
    report_ids = {(str(run),step,model,variant):report for run,step,model,variant,report in conn.execute(
        "SELECT run_id,step,model,variant,id FROM ml.h2_comparison_reports WHERE run_id IN (%s,%s)",(OLD,comparison))}
    variants = conn.execute("SELECT settings->'featureColumns' FROM ml.h2_ablation_runs WHERE id=%s AND status='completed'",
                            (ablation,)).fetchone()[0]
    catalogs = []
    def add(study,model,variant,label,run,report,kind,**extra):
        key=study.lower()+"/"+model+"/"+variant
        catalogs.append(dict(source_id=len(catalogs)+1,key=key,study=study,model=model,variant=variant,label=label,
            source_report_id=report,metadata=dict(stages=["raw"] if study in STEPS else ["raw","allocated"],
               sourceRunId=str(run),kind=kind,**extra)))
    for step, choices in STEPS.items():
        for model in MODELS:
            run = comparison if step == "R09" else OLD
            for variant,label in choices.items():
                report = report_ids[str(run),step,model,variant]
                add(step,model,variant,f"{step} · {MODEL_NAMES[model]} · {label}",run,report,"archived_model",
                    fallbackPolicy="unavailable_preserved",allocation="unavailable")
    for model in ("b0","b1","b2",*MODELS):
        add("R11",model,"reference" if model.startswith("b") else "q4",f"R11 · {model.upper() if model.startswith('b') else MODEL_NAMES[model]}",
            allocation,allocation,"reference" if model.startswith("b") else "archived_model",
            fallbackPolicy="original_reference_rule" if model.startswith("b") else "unavailable_preserved",
            allocation="original_archived")
    for model in MODELS:
        for variant in variants:
            add("R12",model,variant,f"R12 · {MODEL_NAMES[model]} · {variant_label(variant)}",ablation,ablation,"ablation",
                fallbackPolicy="r11_raw_b2_before_allocation",allocation="replayed_original_rule")
    for model in MODELS:
        for features in SETS:
            for preset in PRESETS:
                variant=features+"/"+preset
                report=uuid.uuid5(TUNING,f"candidate/{model}/{features}/{preset}")
                add("R13",model,variant,f"R13 · {MODEL_NAMES[model]} · {SETS[features]} · {PRESETS[preset]}",
                    TUNING,report,"candidate",featureSet=features,preset=preset,
                    fallbackPolicy="r11_raw_b2_before_allocation",allocation="replayed_original_rule")
            variant=features+"/tuned"
            report=uuid.uuid5(TUNING,f"tuned/{model}/{features}")
            add("R13",model,variant,f"R13 · {MODEL_NAMES[model]} · {SETS[features]} · Geçmişe göre ayar",
                TUNING,report,"tuned",featureSet=features,
                fallbackPolicy="r11_raw_b2_before_allocation",allocation="replayed_original_rule")
        add("R13",model,"adaptive",f"R13 · {MODEL_NAMES[model]} · Geçmişe göre girdi kümesi",TUNING,TUNING,"adaptive",
            fallbackPolicy="r11_raw_b2_before_allocation",allocation="replayed_original_rule")
    add("R13","adaptive","global","R13 · Geçmişe göre model ve girdi seçimi",TUNING,TUNING,"global",
        fallbackPolicy="r11_raw_b2_before_allocation",allocation="replayed_original_rule")
    if len(catalogs) != 276:
        raise ValueError(f"Kaynak katalog sayısı beklenenden farklı: {len(catalogs)}.")
    return settings,dict(tuning=str(TUNING),ablation=str(ablation),allocation=str(allocation),
                         comparison=str(comparison),older=str(OLD),snapshot=settings["sources"]["snapshotRunId"]),catalogs

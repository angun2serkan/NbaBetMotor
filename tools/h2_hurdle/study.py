"""R14 second-part methods and prespecified chronological calibration settings."""
MODELS = {"ridge":"Ridge","random_forest":"Random Forest","catboost":"CatBoost","ebm":"EBM"}
YEARS = (2023,2024,2025,2026)
METHODS = {
    "single_core": ("R13 çekirdek referansı","single"),
    "single_role": ("Tek aşamalı · göreli rol","single"),
    "group_corrected": ("Geçmişten seçilen grup düzeltmesi","correction"),
    "hurdle_core_both": ("İki aşamalı · çekirdek","hurdle"),
    "hurdle_role_none": ("İki aşamalı · rol · devre farkı yok","hurdle"),
    "hurdle_role_probability": ("İki aşamalı · rol · fark olasılıkta","hurdle"),
    "hurdle_role_duration": ("İki aşamalı · rol · fark sürede","hurdle"),
    "hurdle_role_both": ("İki aşamalı · rol · fark iki aşamada","hurdle"),
    "joint_core": ("Ortak takım senaryoları · çekirdek","joint"),
    "joint_role": ("Ortak takım senaryoları · göreli rol","joint"),
}
TRAINED = ("single_role","hurdle_core_both","hurdle_role_none",
           "hurdle_role_probability","hurdle_role_duration","hurdle_role_both")
JOINT_BASES = {"joint_core":"hurdle_core_both","joint_role":"hurdle_role_both"}
SCENARIO_COUNT = 256
SCALES = (1.,.75,1.25)
CORRECTION_WIDTHS = (8,4,12)
CORRECTION_STRENGTHS = (.25,.5,1.)
SETTINGS = dict(
    minimumValidationDays=5,minimumValidationPlayers=100,
    correctionWidthsMinutes=list(CORRECTION_WIDTHS),correctionStrengths=[0.,*CORRECTION_STRENGTHS],
    correctionMinimumGroup=30,correctionShrinkage=50,
    scenarioCount=SCENARIO_COUNT,residualScales=list(SCALES),
    minimumScenarioTeams=20,minimumPositiveResiduals=100,maximumResidualTeams=512,
    minimumCalibrationPlayers=100,minimumCalibrationClass=10,
    probabilityCalibration="prior out-of-sample isotonic, identity until adequate support",
    residualCalibration="prior 80% interval score; common random draws across scales",
    scenarioGate="independent Bernoulli conditioned exactly on at least five active players",
    residualBootstrap="whole prior team positive-duration residual block, mapped by ordered role quantiles",
    scenarioAllocation="active-only bounded L2, integer seconds, at least one second for each active player",
    scenarioSupport="at least five past NBA dates, twenty prior team blocks and one hundred positive residuals",
    pointFallback="original raw B2 before team allocation; missing auxiliaries remain null",
    seed=42,
)


def catalog():
    return [dict(sourceId=i+1,key=f"{model}/{method}",model=model,methodId=method,
                 label=f"{name} · {label}",kind=kind,
                 auxiliaryStage="joint_postallocation" if kind=="joint" else "raw_model" if kind=="hurdle" else "unsupported")
            for i,(model,name,method,label,kind) in enumerate(
                (m,n,k,label,kind) for m,n in MODELS.items() for k,(label,kind) in METHODS.items())]

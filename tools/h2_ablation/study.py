"""R12 preregistered comparisons and descriptive decision rules."""
from dataclasses import dataclass

YEARS = (2023, 2024, 2025, 2026)
ROLES = ("all", "starter", "bench_played", "bench_zero", "unknown")
MODELS = {"ridge": "Ridge", "random_forest": "Random Forest", "catboost": "CatBoost", "ebm": "EBM"}


@dataclass(frozen=True)
class Group:
    id: str
    label: str
    description: str
    add_before: str = "base"
    add_after: str | None = None

    def comparisons(self):
        yield "add", self.add_before, self.add_after or f"add_{self.id}"
        yield "drop", f"drop_{self.id}", "full"

    def document(self):
        add, drop = self.comparisons()
        return dict(id=self.id, label=self.label, description=self.description, addBefore=add[1],
                    addAfter=add[2], dropBefore=drop[1], dropAfter=drop[2])


GROUPS = (
    Group("h1", "Güncel H1 süresi", "İlk yarı süresi ve sıfır süre işareti. Çıkarma deneyinde bu süreyi doğrudan kullanan türevler de çıkarılır.", "history", "base"),
    Group("trend", "Süre trendi, kadro ve transfer", "H1/H2 süre eğimleri, öncelikli oyuncunun kadro durumu ve yeni takımdaki geçmiş."),
    Group("quarters", "H1 sapması ve çeyrek süreleri", "Kişisel H1 beklentisinden sapma ile Q2 ve Q1 süre farkı."),
    Group("fouls", "İlk yarı faulleri", "Faul yükü ve Q2 ile Q1 arasındaki faul farkı."),
    Group("production", "Ham H1 performansı", "Şut, top kullanımı, ribaund ve savunma. Çıkarmada bu istatistiklerden hesaplanan kişisel sapmalar da çıkarılır."),
    Group("deviations", "Kişisel performans sapması", "Ham H1 üretimi korunurken, oyuncunun aynı süre için geçmiş üretim beklentisinden sapması.", "add_production"),
    Group("margin", "Devre farkı ve rol", "Takım açısından imzalı ve mutlak devre farkı ile rol etkileşimleri."),
    Group("q4", "Geçmiş Q4 kullanımı", "Devre farkı ve rol korunurken, aynı takım dönemindeki son dört kadro maçının Q4 sıklığı, süresi ve gözlem sayısı.", "add_margin"),
)

COMPONENTS = {
    "trend": {"slope": "H1/H2 süre eğimleri", "absence": "Öncelikli takım arkadaşının kadro durumu", "transfer": "Yeni takım geçmişi"},
    "quarters": {"deviation": "Kişisel H1 süre sapması", "split": "Q2−Q1 süre farkı"},
    "fouls": {"burden": "İlk yarı faul yükü", "split": "Q2−Q1 faul farkı"},
    "production": {"shooting": "Şut üretimi", "handling": "Top kullanımı", "rebounds": "Ribaundlar", "defense": "Savunma istatistikleri"},
}


def comparisons():
    for group in GROUPS:
        for mode, before, after in group.comparisons():
            yield dict(groupId=group.id, mode=mode, beforeVariant=before, afterVariant=after)
        for key, label in COMPONENTS.get(group.id, {}).items():
            yield dict(groupId=group.id, componentId=key, label=label,
                       beforeVariant=f"drop_{group.id}_{key}", afterVariant="full")


VARIANTS = tuple(dict.fromkeys(variant for pair in comparisons()
                               for variant in (pair["beforeVariant"], pair["afterVariant"])))
DECISION_RULE = ("Her modelde tam modelden çıkarma deneyinde maç bazlı %95 aralığın bütünü "
                 "pozitif, en az üç sezonun kazanımı pozitif ve tüm adaylarda kazanım pozitifse tut. "
                 "Aynı üç koşul negatif yönde sağlanıyorsa ele. Diğer sonuçlar kararsız. "
                 "En az iki model aynı yönde karar verdiğinde ve karşı yönde karar veren model bulunmadığında "
                 "o yön grup önerisi olur. Aralıklar keşif amaçlıdır ve çoklu karşılaştırma düzeltmesi içermez.")


def decisions(slices):
    main = {(year, r["model"], r["groupId"]): r for year in (0, *YEARS)
            for r in slices[year, "all"]["rows"] if r["mode"] == "drop"}
    output = []
    for group in GROUPS:
        learners = []
        for model in MODELS:
            row = main[0, model, group.id]
            seasons = [main[y, model, group.id]["common"]["gain"] for y in YEARS]
            lo, hi = row["common"]["low95"], row["common"]["high95"]
            real = row["operational"]["gain"]
            positive = sum(v is not None and v > 0 for v in seasons)
            negative = sum(v is not None and v < 0 for v in seasons)
            status = "uncertain"
            if real is not None and lo is not None and lo > 0 and positive >= 3 and real > 0:
                status = "retain"
            elif real is not None and hi is not None and hi < 0 and negative >= 3 and real < 0:
                status = "remove"
            learners.append(dict(model=model, status=status, positiveSeasons=positive, negativeSeasons=negative))
        retain = sum(m["status"] == "retain" for m in learners)
        remove = sum(m["status"] == "remove" for m in learners)
        status = "retain" if retain >= 2 and not remove else "remove" if remove >= 2 and not retain else "uncertain"
        reason = f"Dört modelde {retain} tut, {remove} ele, {4-retain-remove} kararsız. Ortak oyuncu-maçlar, tüm kadrolar ve sezon tutarlılığı birlikte değerlendirildi."
        output.append(dict(groupId=group.id, status=status, reason=reason, models=learners))
    return output

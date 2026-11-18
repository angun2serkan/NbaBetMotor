"""R13 report labels and fixed scope shared by reduction and verification."""
YEARS = (2023, 2024, 2025, 2026)
ROLES = ("all", "starter", "bench_played", "bench_zero", "unknown")
MODELS = {"ridge": "Ridge", "random_forest": "Random Forest", "catboost": "CatBoost", "ebm": "EBM"}
FEATURE_SETS = {"core": "Çekirdek", "selected": "Seçilmiş", "wide": "Geniş"}
DESCRIPTIONS = {
    "core": "Sezon içi ve son 5/10/20 maçın H1/H2 kartları, oyuncu rolü, güncel H1 ve devre farkının rolle ilişkisi.",
    "selected": "Çekirdek girdiler ile oyuncunun kişisel H1 süre beklentisinden sapması ve Q2−Q1 süre farkı.",
    "wide": "Sekiz araştırma grubunun tamamı. Çekirdeğe trend, kadro ve transfer, H1 sapması, çeyrekler, fauller, ham performans, kişisel üretim sapmaları ve geçmiş Q4 eklenir.",
}
PRESETS = {"default": "Başlangıç", "balanced": "Orta", "flexible": "Esnek"}


def identity(model, feature_set, mode):
    return f"{model}/{feature_set}/{mode}"

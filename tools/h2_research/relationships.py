"""Descriptive H2 associations, computed only for the report reader after scoring."""
import numpy as np


UNIT_KEYS = ["playerId", "teamSeasonId", "seasonEndYear"]


def research_features(step, frame):
    """Restore basketball units from the frozen experiment's scaled input columns."""
    if step == "R04":
        yield "Güncel H1 süresi", "dk", frame.h1Seconds / 60
        yield "Kartta sezon içi ortalama H2", "dk", (12 * frame.card_0_meanH2).where(frame.card_0_validH2 > 0)
    elif step == "R05":
        # The trainer stores a per-appearance slope in seconds divided by 720.
        yield "Son 5 kadro maçında H2 süre eğimi", "dk/maç", (12 * frame.trend_5_slopeH2).where(frame.trend_5_validH2 >= 2)
        yield "Pozisyonunda öncelikli oyunculardan en az biri eksik", "0 → 1", frame.aheadAbsent.where(
            frame.aheadPresent | frame.aheadAbsent)
        yield "Bu sezon takım değiştirdikten sonraki maç", "0 → 1", frame.isTransfer
    elif step == "R06":
        yield "Güncel H1 eksi geçmiş H1 ortalaması", "dk", 12 * frame.h1Delta
        yield "Q2 eksi Q1 süresi", "dk", 12 * frame.quarterDelta
    elif step == "R07":
        yield "İlk yarı faulleri", "faul", 3 * frame.totalFouls
        yield "Q2 eksi Q1 faul sayısı", "faul", 3 * frame.quarterFoulDelta
    elif step == "R08":
        yield "H1 ribaundu eksi kişisel beklenti", "ribaund", frame.delta_0_orb + frame.delta_0_drb
        yield "H1 toplam ribaundu", "ribaund", frame.raw_orb + frame.raw_drb
        yield "H1 asisti eksi kişisel beklenti", "asist", frame.delta_0_ast
        yield "H1 top çalması eksi kişisel beklenti", "top çalma", frame.delta_0_stl
    elif step == "R09":
        yield "Devrede mutlak skor farkı", "sayı", frame.margin.abs()
        yield "Takım açısından imzalı devre farkı", "sayı", frame.margin
        yield "Son 4 kadro maçında ortalama Q4", "dk", (frame.priorQ4MeanSeconds / 60).where(frame.priorQ4Games > 0)
    else:
        raise ValueError(f"Bilinmeyen araştırma: {step}")


def centered_slope(x, y):
    """OLS slope given centered vectors; an invariant predictor has no slope."""
    spread = np.dot(x, x)
    return float(np.dot(x, y) / spread) if spread > 1e-12 else None


def association(frame, label, unit, feature):
    x = feature.to_numpy(dtype=float, na_value=np.nan)
    y = frame.actualH2Seconds.to_numpy(dtype=float, na_value=np.nan)
    known = np.isfinite(x) & np.isfinite(y)
    sample = frame.loc[known, UNIT_KEYS].assign(x=x[known], y=y[known])
    group = sample.groupby(UNIT_KEYS, sort=False)
    centers = group[["x", "y"]].transform("mean")
    # Exclude constant-X groups from the within denominator and report their absence explicitly.
    varies = group.x.transform("max") - group.x.transform("min") > 1e-12
    offsets = (sample.loc[varies, ["x", "y"]] - centers.loc[varies]).to_numpy()
    means = group[["x", "y"]].mean()
    centered_means = (means - means.mean()).to_numpy()
    return dict(featureLabel=label, unit=unit, rows=len(sample), players=sample.playerId.nunique(),
                units=len(means), withinUnits=len(sample.loc[varies, UNIT_KEYS].drop_duplicates()),
                withinRows=int(varies.sum()), withinSlope=centered_slope(*offsets.T),
                betweenSlope=centered_slope(*centered_means.T))


def research_relationship(step, frame):
    measures = [association(frame, label, unit, values) for label, unit, values in research_features(step, frame)]
    primary, *others = measures
    return {**primary, "additional": others}

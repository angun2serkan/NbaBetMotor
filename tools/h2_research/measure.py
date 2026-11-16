"""Paired forecast errors and calibration on a fixed common sample."""
import numpy as np

BAND_SECONDS = 120
MAX_SECONDS = 1440
MODELS = ("ridge", "random_forest", "catboost", "ebm")
YEARS = (2023, 2024, 2025, 2026)
GROUPS = ("starter", "bench_played", "bench_zero", "unknown")


def mean(values):
    return float(values.mean()) if values.size else None


def cluster_interval(values, game):
    if not len(values):
        return None, None
    groups, index = np.unique(game, return_inverse=True)
    if len(groups) < 2:
        return None, None
    center = values.mean()
    totals = np.bincount(index, weights=values - center)
    variance = np.dot(totals, totals) * len(groups) / (len(groups) - 1) / len(values) ** 2
    width = 1.95996398454 * np.sqrt(variance)
    return float(center - width), float(center + width)


def calibration(predicted, actual, game):
    points = []
    # 24:00 belongs to the last closed bin; ties never split across two bins.
    buckets = np.minimum((predicted // BAND_SECONDS).astype(int), MAX_SECONDS // BAND_SECONDS - 1)
    for i, lower in enumerate(range(0, MAX_SECONDS, BAND_SECONDS)):
        selected = buckets == i
        forecast = predicted[selected]
        outcome = actual[selected]
        ids = game[selected]
        err = forecast - outcome
        low, high = cluster_interval(err, ids)
        points.append(dict(fromSeconds=lower, toSeconds=lower + BAND_SECONDS, count=len(err),
                           games=len(np.unique(ids)), predictedSeconds=mean(forecast), actualSeconds=mean(outcome),
                           maeSeconds=mean(np.abs(err)), biasSeconds=mean(err), low95Seconds=low, high95Seconds=high))
    return points


def metrics(study, model, variants, estimates, target, game):
    selected = variants.index(study.primary)
    primary = estimates[:, selected]
    error = primary - target
    absolute = np.abs(estimates - target[:, None])
    baseline = absolute[:, 0]
    effects = []
    for column, variant in enumerate(variants):
        gain = baseline - absolute[:, column]
        gain_low, gain_high = cluster_interval(gain, game)
        parent = study.parents[variant]
        incremental = incr_low = incr_high = None
        if parent:
            difference = absolute[:, variants.index(parent)] - absolute[:, column]
            incremental = mean(difference)
            incr_low, incr_high = cluster_interval(difference, game)
        effects.append(dict(variant=variant, previousVariant=parent, maeSeconds=mean(absolute[:, column]),
                            gainSeconds=mean(gain), low95Seconds=gain_low, high95Seconds=gain_high,
                            incrementalGainSeconds=incremental, incrementalLow95Seconds=incr_low,
                            incrementalHigh95Seconds=incr_high))
    main = effects[selected]
    return dict(model=model, maeSeconds=main['maeSeconds'], biasSeconds=mean(error),
                gainSeconds=main['gainSeconds'], baseMaeSeconds=mean(baseline),
                low95Seconds=main['low95Seconds'], high95Seconds=main['high95Seconds'],
                calibration=calibration(primary, target, game), variantEffects=effects)

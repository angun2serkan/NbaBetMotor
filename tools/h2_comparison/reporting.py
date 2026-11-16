"""Reduce immutable player-game forecasts to paired, filterable research results."""
import math
import numpy as np
from psycopg.types.json import Jsonb

MODELS = ("ridge", "random_forest", "catboost", "ebm")
BANDS = ("0", "1-5", "6-10", "11-15", "16-20", "21+", "unknown")


def interval(difference, game_ids):
    """Cluster-robust interval for a paired mean, treating each NBA game as one cluster."""
    mean = float(difference.mean())
    _, inverse = np.unique(game_ids, return_inverse=True)
    sums = np.bincount(inverse, weights=difference - mean)
    if len(sums) < 2:
        return mean, None, None
    radius = 1.95996398454 * math.sqrt(np.dot(sums, sums) * len(sums) / (len(sums) - 1)) / len(difference)
    return mean, float(mean - radius), float(mean + radius)


def slices(season, groups, bands, sides):
    def split(selected, values, all_key):
        yield all_key, selected
        for key in np.unique(values[selected]):
            yield key.item(), selected[values[selected] == key]
    for year, years in split(np.arange(len(season)), season, 0):
        for group, group_rows in split(years, groups, "all"):
            for band, band_rows in split(group_rows, bands, "all"):
                for side, selected in split(band_rows, sides, "all"):
                    yield (year, group, band, side), selected


def measure(ids, game, target, base, pred, refs, complete):
    y = target[ids]
    active = pred[ids]
    previous = base[ids]
    available = np.isfinite(active) & np.isfinite(y[:, None])
    common = complete[ids]
    games = game[ids][common]
    errors = active[common] - y[common, None]
    absolute = np.abs(errors)
    previous_abs = np.abs(previous[common] - y[common, None])
    n = len(games)
    records, references = [], []
    for col, model in enumerate(MODELS):
        err = errors[:, col]
        gain, low, high = interval(previous_abs[:, col] - absolute[:, col], games) if n else (None,) * 3
        records.append(dict(model=model, coverage=int(available[:, col].sum()),
                            maeSeconds=float(absolute[:, col].mean()) if n else None,
                            biasSeconds=float(err.mean()) if n else None,
                            rmseSeconds=float(np.sqrt(np.mean(err ** 2))) if n else None,
                            baseMaeSeconds=float(previous_abs[:, col].mean()) if n else None,
                            under=int((err < -1e-8).sum()), over=int((err > 1e-8).sum()),
                            gainSeconds=gain, low95Seconds=low, high95Seconds=high))
        for ref_col, name in enumerate(("R04", "R05")):
            reference = refs[ids, ref_col]
            mask = common & np.isfinite(reference)
            count = int(mask.sum())
            references.append(dict(name=name, model=model, count=count,
                maeSeconds=float(np.mean(np.abs(reference[mask]-y[mask]))) if count else None,
                modelMaeSeconds=float(np.mean(np.abs(active[mask,col]-y[mask]))) if count else None))
    return dict(eligible=len(ids), common=n, games=len(np.unique(games)), models=records, references=references)


def publish_metrics(conn, run_id, variant_sets):
    for step, variants in variant_sets.items():
        variants = list(variants)
        def read(model):
            return conn.execute("""
                SELECT season,game_id,player_id,player_group,margin,actual,ref04,ref05,predictions
                FROM ml.h2_comparison_rows WHERE run_id=%s AND step=%s AND model=%s
                ORDER BY season,game_id,player_id
            """, (run_id,step,model)).fetchall()
        keys = None
        for idx, model in enumerate(MODELS):
            rows = read(model)
            if not rows:
                raise ValueError(f"{step}/{model}: tahmin arşivi boş")
            these_keys = [(r[0],r[1],r[2]) for r in rows]
            if keys is None:
                keys = these_keys
                season = np.array([r[0] for r in rows])
                game = np.array([r[1] for r in rows])
                groups = np.array([r[3] for r in rows])
                if set(season) != {2023,2024,2025,2026}:
                    raise ValueError(f"{step}: dört sezon bekleniyor")
                margins = np.array([r[4] for r in rows], dtype=float)
                bands = np.array(BANDS)[np.digitize(np.abs(margins), [0,5,10,15,20,np.inf], right=True)]
                sides = np.select([margins == 0,margins > 0,margins < 0], ["tied","leading","trailing"], "unknown")
                target = np.array([r[5] for r in rows], dtype=float)
                refs = np.array([r[6:8] for r in rows], dtype=float)
                predictions = np.empty((len(rows),len(variants),len(MODELS)))
            elif these_keys != keys or not np.array_equal(target, np.array([r[5] for r in rows],dtype=float),equal_nan=True):
                raise ValueError(f"{step}/{model}: model arşivlerinin kapsamı veya hedefi uyuşmuyor")
            predictions[:,:,idx] = np.array([[r[8].get(v) for v in variants] for r in rows], dtype=float)
            del rows
        complete = np.isfinite(target) & np.isfinite(predictions).all(axis=(1, 2))
        with conn.transaction(), conn.cursor() as writer:
            writer.execute("DELETE FROM ml.h2_comparison_cells WHERE run_id=%s AND step=%s", (run_id,step))
            with writer.copy("COPY ml.h2_comparison_cells (run_id,step,variant,season,player_group,band,side,metrics) FROM STDIN") as sink:
                for dimensions, selected in slices(season,groups,bands,sides):
                    for i, variant in enumerate(variants):
                        metrics = measure(selected, game, target, predictions[:,0,:], predictions[:,i,:], refs, complete)
                        sink.write_row((run_id,step,variant,*dimensions,Jsonb(metrics)))

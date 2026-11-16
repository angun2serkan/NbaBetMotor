"""Replay the published R06–R08 Ridge experiments against the extracted inputs."""
import argparse
import json
import sys
from uuid import UUID

import numpy as np
import psycopg

from features import VARIANTS, load_season


def parity(frame, step, year):
    variants = VARIANTS[step]
    columns = list(dict.fromkeys(column for subset in variants.values() for column in subset))
    inputs = frame[columns].to_numpy(dtype=float)
    inputs = np.column_stack((np.ones(len(frame)), inputs))
    targets = frame.actualH2Seconds.to_numpy(dtype=float)
    complete = np.isfinite(inputs).all(axis=1)
    trainable = complete & np.isfinite(targets)
    results = {method: np.full(len(frame), np.nan) for method in variants}
    gram = np.zeros((inputs.shape[1], inputs.shape[1]))
    cross = np.zeros(inputs.shape[1])
    sample_count = 0
    for _, day_indices in frame.groupby("gameDate", sort=True).indices.items():
        if frame.isScored.iat[day_indices[0]] and sample_count >= 30:
            for method, fields in variants.items():
                selected = [0] + [columns.index(field) + 1 for field in fields]
                penalty = np.eye(len(selected))
                penalty[0, 0] = 0  # The original Ridge does not penalize the intercept.
                weights = np.linalg.solve(gram[np.ix_(selected, selected)] + penalty, cross[selected])
                values = np.clip(inputs[day_indices][:, selected] @ weights, 0, 1440)
                if step == "R08" and method in ("shooting", "handling", "rebounds", "defense"):
                    values[~complete[day_indices]] = np.nan
                results[method][day_indices] = values
        train_indices = day_indices[trainable[day_indices]]
        today = inputs[train_indices]
        gram += today.T @ today
        cross += today.T @ targets[train_indices]
        sample_count += len(train_indices)
    checks = []
    for method, predicted in results.items():
        original = frame[f"archived_{step}_{method}"].to_numpy(dtype=float)
        mask = np.isfinite(original)
        mask_errors = int(np.count_nonzero(mask != np.isfinite(predicted)))
        error = float(np.max(np.abs(predicted[mask] - original[mask]), initial=0))
        if mask_errors or not np.isfinite(error) or error > 1e-6:
            raise ValueError(f"{year} {step}/{method}: {mask_errors} kapsam farkı, {error} sn sayısal fark.")
        checks.append(dict(season=year, step=step, variant=method, scored=int(mask.sum()), maxErrorSeconds=error))
    return checks


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source-run", type=UUID, required=True)
    options = parser.parse_args()
    checks = []
    with psycopg.connect("", autocommit=True) as connection:
        for year in (2023, 2024, 2025, 2026):
            frame = load_season(connection, year, options.source_run)
            for step in ("R06", "R07", "R08"):
                checks.extend(parity(frame, step, year))
    json.dump(dict(sourceRunId=str(options.source_run), comparisons=checks), sys.stdout, indent=2)
    print()


if __name__ == "__main__":
    main()

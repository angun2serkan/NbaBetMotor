"""Pinned R13 covariates plus strictly prior-day relative team-minute roles."""
from collections import defaultdict
from fractions import Fraction
from hashlib import sha256
import json
from pathlib import Path
import shutil
import subprocess
import sys

import numpy as np
import pandas as pd
import psycopg

from design import TOOLS, YEARS, FULL, MODELS


def source_info(conn,tuning,usage):
    row = conn.execute("SELECT settings,source_allocation_id FROM ml.h2_tuning_runs WHERE id=%s AND status='completed'",(tuning,)).fetchone()
    other = conn.execute("SELECT document->'sources' FROM ml.h2_published_usage_reports WHERE id=%s",(usage,)).fetchone()
    if row is None or other is None or str(other[0]["tuning"]) != str(tuning):
        raise ValueError("Completed, matching R13 and R14 archive sources are required.")
    settings,allocation = row
    return settings,dict(tuningRunId=str(tuning),usageReportId=str(usage),allocationReportId=str(allocation),
                         snapshotRunId=settings["sources"]["snapshotRunId"])


def add_roles(frame):
    totals = defaultdict(lambda:[0,0])
    output = np.empty((len(frame),4))
    support = np.empty(len(frame),dtype=int)
    means = np.full(len(frame),np.nan)
    for day,today in frame.groupby("gameDate",sort=True):
        by_team,pending = defaultdict(list),[]
        for i,row in zip(today.index,today.itertuples(index=False),strict=True):
            key = row.seasonEndYear,row.teamSeasonId,row.playerId
            count,total = totals[key]
            mean = Fraction(total,count) if count else None
            by_team[row.gameId,row.teamSeasonId].append((i,mean,count))
            value = int(row.h1Seconds+row.actualH2Seconds) if np.isfinite(row.h1Seconds) and np.isfinite(row.actualH2Seconds) else None
            pending.append((key,value))
        for players in by_team.values():
            valid = [mean for _,mean,_ in players if mean is not None]
            ordered = sorted(valid,reverse=True)
            total_mean = sum(valid)
            for i,mean,count in players:
                rank = ordered.index(mean)+1 if mean is not None else 0
                share = float(mean/total_mean) if mean is not None and total_mean else 0.
                output[i] = rank/16,share,count/20,float(mean is None)
                support[i] = count
                means[i] = float(mean) if mean is not None else np.nan
        # All candidates on the NBA date are formed before any current outcome is appended.
        for key,value in pending:
            if value is not None:
                totals[key][0] += 1
                totals[key][1] += value
    frame[["usageRank","usageShare","usageSupport","usageUnknown"]] = output
    frame["usagePastCount"],frame["usagePastMean"] = support,means
    return frame


def prepare(root,tuning,usage,cached_inputs=None):
    (root/"inputs").mkdir(parents=True,exist_ok=True)
    (root/"features").mkdir(parents=True,exist_ok=True)
    with psycopg.connect() as conn:
        settings,sources = source_info(conn,tuning,usage)
        choices = {year:{model:{} for model in MODELS} for year in YEARS}
        for year,day,key,preset,parameters in conn.execute("""SELECT (selection->>'season')::int,day::text,choice_key,
            selection->>'preset',selection->'parameters' FROM ml.h2_tuning_selections
            WHERE run_id=%s AND choice_key IN ('ridge/core','random_forest/core','catboost/core','ebm/core')""",(tuning,)):
            model = key.split('/')[0]
            if parameters != settings["presets"][model][preset]:
                raise ValueError("The prior-selected R13 parameter record differs from its preset.")
            choices[year][model][day] = dict(preset=preset,parameters=parameters)
    if any(not (root/"inputs"/f"{year}.pkl").exists() for year in YEARS) and not cached_inputs:
        subprocess.run([sys.executable,str(TOOLS/"h2_usage"/"prepare_inputs.py"),"--workspace",str(root)],check=True)
    hashes = {}
    for year in YEARS:
        path = root/"inputs"/f"{year}.pkl"
        if not path.exists():
            shutil.copyfile(cached_inputs/f"{year}.pkl",path)
        original_hash = sha256(path.read_bytes()).hexdigest()
        if original_hash != settings["sourceInputSha256"][str(year)]:
            raise ValueError(f"Pinned source covariates changed: {year}.")
        frame = pd.read_pickle(path).reset_index(drop=True)
        frame = add_roles(frame)
        days = set(frame.loc[frame.isScored,"gameDate"])
        if any(set(choices[year][model]) != days for model in MODELS):
            raise ValueError("The dated R13 core preset choices do not match candidate dates.")
        metadata = ["gameDate","gameId","teamSeasonId","playerId","seasonEndYear","isScored","actualH2Seconds",
                    "usagePastCount","usagePastMean"]
        destination = root/"features"/f"{year}.pkl"
        frame[list(dict.fromkeys(metadata+list(FULL)))].to_pickle(destination)
        (root/"features"/f"{year}-choices.json").write_text(json.dumps(choices[year],sort_keys=True))
        hashes[str(year)] = dict(source=original_hash,features=sha256(destination.read_bytes()).hexdigest(),
                                choices=sha256((root/"features"/f"{year}-choices.json").read_bytes()).hexdigest())
    return settings,sources,hashes

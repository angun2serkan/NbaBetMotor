"""Read and validate R13 forecasts against the pinned R12 inputs and R11 outcomes."""
from hashlib import sha256
import json
import zlib

import numpy as np
import pandas as pd

from metrics import all_learned
from h2_allocation.reference import input_score
from study import YEARS

KEYS = ["gameId", "teamSeasonId", "playerId"]
RECORD = np.dtype([("game", "<i8"), ("team", "<i8"), ("player", "<i8"), ("prediction", "<f8")])
META = ["gameDate", *KEYS, "group", "seasonEndYear", "margin", "h1Seconds", "h1Fouls",
        "aheadAbsent", "isTransfer", "teamAppearances", "priorQ4Games"]


def require(ok, message):
    if not ok:
        raise ValueError(message)


def load_source(conn, directory, allocation, settings):
    frames, checksums = [], {}
    for year in YEARS:
        path = directory / "inputs" / f"{year}.pkl"
        note = json.loads(path.with_suffix(".json").read_text())
        checksums[str(year)] = sha256(path.read_bytes()).hexdigest()
        require(checksums[str(year)] == note["sha256"] == settings["sourceInputSha256"][str(year)], "R13 girdi özeti değişti.")
        require(note["identity"]["sources"] == settings["sources"] and note["identity"]["year"] == year,
                "R13 girdi kaynak kimliği farklı.")
        original = pd.read_pickle(path)
        require(original.seasonEndYear.eq(year).all() and original.gameDate.is_monotonic_increasing,
                "R13 kaynak sezonu veya sıralaması farklı.")
        scored = original.loc[original.isScored]
        frame = scored[META].copy()
        frame["inputActual"] = scored.actualH2Seconds
        for feature_set, columns in settings["featureColumns"].items():
            complete = original[list(columns)].notna().all(axis=1)
            valid = complete & original.actualH2Seconds.notna()
            daily = valid.groupby(original.gameDate).sum()
            past = daily.cumsum().shift(fill_value=0)
            frame[f"training_{feature_set}"] = scored.gameDate.map(past).astype(int)
            frame[f"ok_{feature_set}"] = (complete.loc[original.isScored].to_numpy() &
                (frame[f"training_{feature_set}"].to_numpy() >= settings["minimumTrainingRows"]))
        frames.append(frame)
    frame = pd.concat(frames, ignore_index=True)
    reference = conn.execute("""
        SELECT game_id,team_id,player_id,season,day::text,player_group,h1,actual,reference_team,
            raw->>'b2',(allocated->>'b2')::int
        FROM ml.h2_allocation_rows WHERE report_id=%s
        """, (allocation,)).fetchall()
    other = pd.DataFrame(reference, columns=KEYS+["refSeason","refDay","refRole","refH1","actual","refTeam","b2Text","b2Allocated"])
    frame = frame.merge(other,on=KEYS,how="left",sort=False,validate="one_to_one")
    require(len(frame) == len(other) and frame.refTeam.eq(True).all(), "R13/R11 aday kapsamı farklı.")
    require(frame.group.eq(frame.refRole).all() and frame.seasonEndYear.eq(frame.refSeason).all() and
            frame.gameDate.eq(frame.refDay).all() and np.array_equal(frame.refH1,frame.h1Seconds,equal_nan=True) and
            np.array_equal(frame.actual,frame.inputActual,equal_nan=True), "R13/R11 kimlik veya hedef farklı.")
    require(frame.actual.between(0,1440).all(), "R13 hedefi geçersiz.")
    frame["b2Exact"] = frame.b2Text.map(input_score)
    frame["b2Raw"] = frame.b2Text.astype(float)
    frame["teamIndex"] = frame.groupby(["gameId","teamSeasonId"],sort=False).ngroup()
    teams = list(frame.groupby("teamIndex",sort=True).indices.values())
    support = {key: all_learned(frame,~frame[f"ok_{key}"].to_numpy()) for key in settings["featureColumns"]}
    common = np.logical_and.reduce(list(support.values()))
    return frame,teams,support,common,checksums


def read_candidate(conn, report, model, feature_set, preset, frame):
    grid = {day: np.asarray(i) for day,i in frame.groupby("gameDate",sort=False).indices.items()}
    result = np.full(len(frame),np.nan)
    seen, digest = set(),sha256()
    keys = frame[KEYS].to_numpy()
    with conn.cursor(name="r13_candidate_stream") as cur:
        cur.itersize = 128
        cur.execute("""SELECT season,day::text,training_count,player_count,forecast_payload FROM ml.h2_tuning_days
            WHERE run_id=%s AND model=%s AND feature_set=%s AND preset=%s ORDER BY season,day""",
            (report,model,feature_set,preset))
        for season,day,train,count,payload in cur:
            require(day in grid and day not in seen,"R13 tahmin günleri farklı.")
            seen.add(day)
            i = grid[day]
            require(len(i) == count and frame.seasonEndYear.iloc[i].eq(season).all() and
                    frame[f"training_{feature_set}"].iloc[i].eq(train).all(),"R13 eğitim geçmişi veya gün kapsamı farklı.")
            raw = zlib.decompress(payload)
            packet = np.frombuffer(raw,dtype=RECORD)
            require(len(packet) == count,"R13 günlük paket satır sayısı farklı.")
            for column,key in enumerate(("game","team","player")):
                require(np.array_equal(packet[key],keys[i,column]),"R13 günlük oyuncu kimlikleri farklı.")
            values = packet["prediction"]
            finite = np.isfinite(values)
            require(np.array_equal(finite,frame[f"ok_{feature_set}"].to_numpy()[i]) and not np.isinf(values).any() and
                    np.all((values[finite] >= 0) & (values[finite] <= 1440)),"R13 tahmin desteği farklı.")
            result[i] = values
            digest.update(day.encode())
            digest.update(raw)
    require(seen == grid.keys(),f"R13 günlük arşivi eksik: {model}/{feature_set}/{preset}.")
    return result,digest.hexdigest()

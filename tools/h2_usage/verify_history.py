"""Independent chronological replay of R14 grouping from the pinned source frames."""
import argparse
from collections import defaultdict
from fractions import Fraction
from hashlib import sha256
from itertools import groupby
import json
from pathlib import Path
import uuid

import pandas as pd
import psycopg


WINDOWS = (0,5,10,20)


def require(ok,message):
    if not ok:
        raise ValueError(message)


def replay(directory):
    frames,hashes = [],{}
    for year in (2023,2024,2025,2026):
        path = directory / f"{year}.pkl"
        digest = sha256(path.read_bytes()).hexdigest()
        note = json.loads(path.with_suffix(".json").read_text())
        require(digest == note["sha256"],f"Source frame changed: {year}.")
        frame = pd.read_pickle(path)
        require(frame.seasonEndYear.eq(year).all(),f"Unexpected source season: {year}.")
        hashes[str(year)] = digest
        frames.append(frame[["seasonEndYear","gameDate","gameId","teamSeasonId","playerId",
                             "h1Seconds","actualH2Seconds","isScored"]])
    frame = pd.concat(frames,ignore_index=True).sort_values(["gameDate","gameId","teamSeasonId","playerId"])
    history,expected,scored = defaultdict(list),{},{}
    for day,rows in groupby(frame.itertuples(index=False,name=None),key=lambda row:row[1]):
        pending,team_values = [],defaultdict(dict)
        for year,date,game,team,player,h1,h2,is_scored in rows:
            old = history[year,team,player]
            key = game,team,player
            if is_scored:
                require(key not in scored,"Duplicate scored player-game.")
                scored[key] = (year,date,None if pd.isna(h1) else int(h1),None if pd.isna(h2) else int(h2))
                for window in WINDOWS:
                    previous = old[-window:] if window else old
                    values = [v for _,v in previous if v is not None]
                    count,total = len(values),sum(values)
                    mean = Fraction(total,count) if count else None
                    last = previous[-1][0] if previous else None
                    expected[key,window] = (count,total,mean,last)
                    if mean is not None:
                        team_values[game,team,window][player] = mean
            total = int(h1+h2) if pd.notna(h1) and pd.notna(h2) else None
            pending.append(((year,team,player),(date,total)))
        for (game,team,window),players in team_values.items():
            ordered = sorted(players.values(),reverse=True)
            for player,mean in players.items():
                key = ((game,team,player),window)
                expected[key] = (*expected[key],ordered.index(mean)+1)
        for key,value in pending:
            history[key].append(value)
    expected = {key: value if len(value) == 5 else (*value,None) for key,value in expected.items()}
    return scored,expected,hashes


def verify(conn,run,directory):
    scored,expected,hashes = replay(directory)
    rows = conn.execute("""SELECT row_id,game_id,team_id,player_id,season,day::text,h1,actual
                           FROM ml.h2_usage_rows WHERE run_id=%s""",(run,)).fetchall()
    require(len(rows) == len(scored),"Scored player-game count differs from pinned source.")
    identities = {}
    for identity,game,team,player,year,day,h1,actual in rows:
        key = game,team,player
        require(scored.get(key) == (year,day,h1,actual),f"Source player-game mismatch: {key}.")
        identities[identity] = key
    seen,no_history = set(),0
    with conn.cursor(name="r14_independent_history") as cursor:
        cursor.itersize = 4096
        cursor.execute("""SELECT row_id,history_window,past_count,past_total_seconds,past_avg_seconds,
                                 usage_rank,last_observed_day::text
                          FROM ml.h2_usage_windows WHERE run_id=%s""",(run,))
        for identity,window,count,total,mean,rank,last in cursor:
            key = identities[identity],window
            require(key not in seen and key in expected,"Duplicate or unexpected history row.")
            seen.add(key)
            n,s,average,date,r = expected[key]
            require((count,total,rank,last) == (n,s,r,date),f"History/rank/date differs: {key}.")
            require((mean is None and average is None) or
                    (mean is not None and average is not None and abs(float(mean)-float(average)) < 1e-8),
                    f"History mean differs: {key}.")
            require(last is None or last < scored[key[0]][1],f"Current or future day entered history: {key}.")
            no_history += int(count == 0)
    require(seen == set(expected),"Some expected window rows are absent.")
    return dict(runId=str(run),playerGames=len(scored),checkedHistoryRows=len(seen),
        windows=list(WINDOWS),noHistoryWindowRows=no_history,inputSha256=hashes,
        method="Independent same-season/team prior-day roster replay with rational means and shared competition ranks")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--run",required=True,type=uuid.UUID)
    parser.add_argument("--inputs",required=True,type=Path)
    parser.add_argument("--proof",type=Path)
    args = parser.parse_args()
    with psycopg.connect() as conn:
        conn.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY")
        result = verify(conn,args.run,args.inputs)
    if args.proof:
        args.proof.write_text(json.dumps(result,ensure_ascii=False,indent=2)+"\n")
    print(result)

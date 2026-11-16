"""Player-weighted, game-clustered before/after errors on common teams."""
import io

import numpy as np
import pandas as pd
from psycopg import sql

from archive import YEARS
from reference import BUDGET, METHODS, REFERENCES


def average(values):
    return float(np.mean(values)) if len(values) else None


def interval(values, games):
    _, group = np.unique(games, return_inverse=True)
    if not len(group) or group.max() < 1:
        return None, None
    mean = values.mean()
    sums = np.bincount(group, weights=values-mean)
    width = 1.95996398454 * np.sqrt((sums @ sums) * len(sums) / (len(sums)-1)) / len(values)
    return float(mean-width), float(mean+width)


def evaluate(frame, methods):
    target = frame.actual.to_numpy()
    games = frame.game_id.to_numpy()
    base_raw = np.abs(frame.raw_b2.to_numpy() - target)
    base_allocated = np.abs(frame.allocated_b2.to_numpy() - target)
    records = []
    for method in methods:
        raw = frame[f"raw_{method}"].to_numpy() - target
        allocated = frame[f"allocated_{method}"].to_numpy() - target
        if not np.all(np.isfinite(raw)) or not np.all(np.isfinite(allocated)):
            raise ValueError("Ortak puanlama diliminde eksik süre bulundu.")
        raw_abs, allocated_abs = np.abs(raw), np.abs(allocated)
        adjustment, vs_b2 = raw_abs - allocated_abs, base_allocated - allocated_abs
        low, high = interval(adjustment, games)
        paired_low, paired_high = interval(vs_b2, games)
        records.append(dict(id=method,rawMaeSeconds=average(raw_abs),allocatedMaeSeconds=average(allocated_abs),
                            rawBiasSeconds=average(raw),allocatedBiasSeconds=average(allocated),
                            allocationGainSeconds=average(adjustment),allocationLow95Seconds=low,allocationHigh95Seconds=high,
                            rawGainVsB2Seconds=average(base_raw - raw_abs),gainVsB2Seconds=average(vs_b2),
                            low95VsB2Seconds=paired_low,high95VsB2Seconds=paired_high))
    return records


def load_frame(conn, report):
    numbers = [sql.SQL("({table}->>{method})::float8 AS {column}").format(
        table=sql.Identifier(table),method=sql.Literal(method),column=sql.Identifier(f"{table}_{method}"))
        for table in ("raw","allocated") for method in METHODS]
    query = sql.SQL("""COPY (SELECT season,day,game_id,team_id,player_id,player_group,actual,
        is_common AS common,reference_team AS ref,team_status,b0_source,b1_source,b2_source,{}
        FROM ml.h2_allocation_rows WHERE report_id=%s ORDER BY game_id,team_id,player_id)
        TO STDOUT WITH (FORMAT CSV,HEADER)""").format(sql.SQL(",").join(numbers))
    data = io.BytesIO()
    with conn.cursor() as cur, cur.copy(query,(report,)) as reader:
        for chunk in reader:
            data.write(chunk)
    data.seek(0)
    frame = pd.read_csv(data, true_values=["t"],false_values=["f"],float_precision="round_trip")
    frame['teamKey'] = frame.groupby(['game_id','team_id'],sort=False).ngroup()
    return frame


def slice_results(frame):
    methods = [f"{name}_{m}" for name in ('raw','allocated') for m in METHODS]
    common_teams = frame.loc[frame.common].groupby('teamKey')[methods].sum(min_count=1)
    if not np.all(common_teams[[f'allocated_{m}' for m in METHODS]].to_numpy() == BUDGET):
        raise ValueError("Ortak takım bütçesi tutarsız.")
    slices = {}
    for season in (0, *YEARS):
        season_rows = frame if season == 0 else frame[frame.season == season]
        for group in ('all','starter','bench_played','bench_zero','unknown'):
            rows = season_rows if group == 'all' else season_rows[season_rows.player_group == group]
            common, refs = rows[rows.common], rows[rows.ref]
            totals = common_teams.loc[common.teamKey.unique()]
            team_metrics = []
            for m in METHODS:
                raw = totals[f'raw_{m}'].to_numpy()
                after = totals[f'allocated_{m}'].to_numpy()
                team_metrics.append(dict(id=m,teamGames=len(raw),
                    rawBudgetMaeSeconds=average(np.abs(raw-BUDGET)),allocatedBudgetMaeSeconds=average(np.abs(after-BUDGET)),
                    rawMinSeconds=float(raw.min()) if len(raw) else None,rawMaxSeconds=float(raw.max()) if len(raw) else None))
            slices[season,group] = dict(eligible=len(rows),common=len(common),games=common.game_id.nunique(),teamGames=len(totals),
                    referenceCount=len(refs),methods=evaluate(common,METHODS),referenceOnly=evaluate(refs,REFERENCES),
                    teamTotals=team_metrics)
    return slices


def scope(frame, warm):
    out = dict(firstScoredDate="2023-01-01",seasons=list(YEARS),warmupGames=warm,
               lastScoredDate=frame.day.max())
    for label, sub in (('eligible',frame),('common',frame[frame.common]),('reference',frame[frame.ref])):
        out.update({f"{label}Games":sub.game_id.nunique(),f"{label}TeamGames":sub.teamKey.nunique(),
                    f"{label}PlayerGames":len(sub)})
    return out

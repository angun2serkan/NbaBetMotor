"""Audit an R09 publication against R03 game packets and its archived predictions."""
import argparse
from collections import defaultdict, deque
from hashlib import sha256
from itertools import groupby, product
import json
from pathlib import Path
from uuid import UUID

import numpy as np
import pandas as pd
import psycopg

from verify_publication import MODELS, check_cell, close, require

VARIANTS = ("base", "margin", "role_margin", "q4")
YEARS = (2023, 2024, 2025, 2026)


def thresholds_test():
    from reporting import add_r09_metrics
    actual = np.array([1079., 1080., 1081., 1200.])
    forecasts = np.full((4, 2, 4), 1080.)
    forecasts[:, 0, 0] = [1080., 1079., 1080., 1080.]
    forecasts[:, 1, 0] = [899., 900., 902., 1380.]
    forecasts[:, 0, 1] = 0.
    metrics = {"models": [dict() for _ in MODELS]}
    add_r09_metrics(metrics, np.arange(4), 1, ["base", "margin"], forecasts, actual, np.arange(4))
    actual_long, forecast_long = metrics["models"][0]["longMinutes"].values()
    require((actual_long["count"],actual_long["under180Count"],actual_long["missedSeconds"]) == (3,1,359.),
            "18:00, 3:00 ve 2:59 sınırları uyuşmuyor.")
    require((forecast_long["count"],forecast_long["under180Count"]) == (3,1), "Sabit temel grubu hatalı.")
    require(metrics["models"][1]["longMinutes"]["baseline18Plus"]["under180Rate"] is None,
            "Boş grubun oranı boş olmalı.")


def raw_labels(conn, source_id):
    snapshot_id, = conn.execute("SELECT (report_json::jsonb->>'snapshotRunId')::uuid "
                                "FROM ml.h2_performance_runs WHERE id=%s", (source_id,)).fetchone()
    rows = []
    with conn.transaction(), conn.cursor(name="r09_raw_targets") as cursor:
        cursor.execute("""SELECT g.game_date, g.game_id, g.season_end_year, t.hash, t.payload, i.payload::jsonb->'teamScores'
                          FROM ml.h2_snapshot_games g JOIN ml.h2_snapshot_targets t ON t.hash=g.target_hash
                          JOIN ml.h2_snapshot_inputs i ON i.hash=g.input_hash
                          WHERE g.run_id=%s AND g.exclusion_reason IS NULL ORDER BY g.game_date,g.game_id""", (snapshot_id,))
        for day, game, year, digest, payload, teams in cursor:
            require(sha256(payload.encode()).hexdigest() == digest, "R03 hedef paketi özeti uyuşmuyor.")
            margins = {t['teamSeasonId']: t['scoreDifference'] for t in teams}
            for team in teams:
                q1, q2 = team['q1Points'], team['q2Points']
                if None not in (q1, q2, team['opponentH1Points']):
                    close(margins[team['teamSeasonId']], q1 + q2 - team['opponentH1Points'])
            for item in json.loads(payload):
                q3, q4, team = (item[key] for key in ('q3Seconds','q4Seconds','teamSeasonId'))
                require(item['h2Seconds'] == (None if None in (q3,q4) else q3+q4), "Regülasyon H2 hedefi hatalı.")
                rows.append((day.isoformat(),year,game,item['playerId'],team,item['h2Seconds'],margins[team],q4))
    return pd.DataFrame(rows, columns=['gameDate','seasonEndYear','gameId','playerId','teamSeasonId',
                                       'actualH2Seconds','margin','observedQ4'])


def check_q4_features(raw, frames):
    # Consume the independent R03 label series after collecting every player's prior on the day.
    expected = {}
    for _, season in raw.groupby('seasonEndYear'):
        histories = {}
        for _, day in groupby(season.itertuples(), key=lambda row: row.gameDate):
            pending = list(day)
            for row in pending:
                team, history = histories.get(row.playerId, (row.teamSeasonId, ()))
                observations = [q for q in history if pd.notna(q)] if team == row.teamSeasonId else ()
                expected[row.gameId,row.playerId] = (len(observations),
                    sum(q > 0 for q in observations)/len(observations) if observations else 0.,
                    sum(observations)/len(observations) if observations else 0.)
            for row in pending:
                team, history = histories.get(row.playerId, (None, None))
                if team != row.teamSeasonId:
                    histories[row.playerId] = row.teamSeasonId, deque(maxlen=4)
                histories[row.playerId][1].append(row.observedQ4)
    keys = ['gameId','playerId']
    raw = raw.sort_values(keys).reset_index(drop=True)
    frame = pd.concat(frames, ignore_index=True).sort_values(keys).reset_index(drop=True)
    require(not raw.duplicated(keys).any() and np.array_equal(raw[keys], frame[keys]), "R03 kadro kapsamı uyuşmuyor.")
    for key in ('seasonEndYear','teamSeasonId','margin','actualH2Seconds'):
        require(np.array_equal(frame[key].to_numpy(float),raw[key].to_numpy(float),equal_nan=True),
                f'R03 arşivi ile model girdisi uyuşmuyor: {key}')
    require(np.array_equal(frame.gameDate,raw.gameDate), "R03 tarihleri uyuşmuyor.")
    observed = np.array([expected[r.gameId,r.playerId] for r in raw.itertuples()])
    for idx, key in enumerate(('priorQ4Games','priorQ4PlayRate','priorQ4MeanSeconds')):
        require(np.allclose(frame[key], observed[:,idx], rtol=1e-10, atol=1e-9),
                f'R03 Q4 geçmişi ile model girdisi uyuşmuyor: {key}')
    return dict(sourceGames=int(raw.gameId.nunique()),sourcePlayerGames=len(raw),
                checkedHistoricalQ4PlayerGames=len(observed),zeroHistoryPlayerGames=int((observed[:,0]==0).sum()),
                saturatedQ4WindowPlayerGames=int((observed[:,0]==4).sum()))


def expected_forecasts(frames, settings):
    variant_columns = settings['featureColumns']['R09']
    coalition = list(dict.fromkeys(f for v in VARIANTS for f in variant_columns[v]))
    require(not {'actualH2Seconds','observedQ4','q4Seconds','q3Seconds'}.intersection(coalition),
            'Maç sonu etiketi girişlere eklenmiş.')
    blocks = []
    for frame in frames:
        fit = frame[coalition].notna().all(axis=1) & frame.actualH2Seconds.notna()
        daily = fit.groupby(frame.gameDate).sum().sort_index()
        trained = frame.gameDate.map(daily.cumsum().shift(1,fill_value=0)) >= settings['minimumTrainingRows']
        block = frame[['seasonEndYear','gameDate','teamSeasonId','gameId','playerId','group','h1Seconds','margin',
                       'actualH2Seconds','r04Seconds','r05Seconds']].copy()
        for variant in VARIANTS:
            block[f'available_{variant}'] = trained & frame[variant_columns[variant]].notna().all(axis=1)
        blocks.append(block[frame.isScored])
    return pd.concat(blocks, ignore_index=True).sort_values(['seasonEndYear','gameId','playerId']).reset_index(drop=True)


def read_forecasts(conn, run_id, data):
    expected = data[[f'available_{variant}' for variant in VARIANTS]].to_numpy(bool)
    predictions = np.empty((len(data),len(VARIANTS),len(MODELS)))
    hashes = {}
    for i, model in enumerate(MODELS):
        records = conn.execute("""SELECT season,game_id,player_id,team_id,day,player_group,h1,margin,actual,ref04,ref05,predictions
               FROM ml.h2_comparison_rows WHERE run_id=%s AND step='R09' AND model=%s ORDER BY season,game_id,player_id""",
               (run_id,model)).fetchall()
        require(len(records) == len(data), 'Oyuncu-maç arşiv sayısı uyuşmuyor.')
        for idx, col in ((0,'seasonEndYear'),(1,'gameId'),(2,'playerId'),(3,'teamSeasonId'),(6,'h1Seconds'),(7,'margin'),
                         (8,'actualH2Seconds'),(9,'r04Seconds'),(10,'r05Seconds')):
            require(np.array_equal(np.array([r[idx] for r in records],float), data[col].to_numpy(float), equal_nan=True),
                    f'Arşiv ile R03/R05 uyuşmuyor: {col}')
        require(np.array_equal([r[4].isoformat() for r in records],data.gameDate) and
                np.array_equal([r[5] for r in records],data.group), 'Arşiv tarih/rol bilgisi uyuşmuyor.')
        require(all(set(r[-1]) == set(VARIANTS) for r in records), 'Eksik/fazla tahmin varyantı.')
        values = np.array([[r[-1][v] for v in VARIANTS] for r in records],float)
        require(np.array_equal(np.isfinite(values),expected), f'{model} eğitim geçmişi veya tahmin kapsamı uyuşmuyor.')
        require(np.all(np.isnan(values) | ((values >= 0) & (values <= 1440))), 'Süre sınırı aşıldı.')
        hashes[model] = sha256(values.astype('<f8',copy=False).tobytes()).hexdigest()
        predictions[:,:,i] = values
    return predictions,hashes


def band_and_side(margin):
    if pd.isna(margin):
        return 'unknown','unknown'
    if margin == 0:
        return '0','tied'
    side = 'leading' if margin > 0 else 'trailing'
    for high in (5,10,15,20):
        if abs(margin) <= high:
            return f'{high-4}-{high}',side
    return '21+',side


def dimensions(data):
    # Enumerate observed raw combinations and roll each up, independently of the publisher.
    index = defaultdict(list)
    for (year,grp,margin), indices in data.groupby(['seasonEndYear','group','margin'],dropna=False).indices.items():
        band,side = band_and_side(margin)
        for key in product((0,int(year)),('all',grp),('all',band),('all',side)):
            index[key].append(indices)
    return {key: np.concatenate(parts) for key,parts in index.items()}


def audit_cell(body, selection, variant_index, data, estimates, common, verification):
    n = int(common[selection].sum())
    require(body['eligible'] == len(selection) and body['common'] == n, 'Ortak oyuncu-maç paydası uyuşmuyor.')
    ids = selection[common[selection]]
    actual = data.actualH2Seconds.to_numpy(float)[ids]
    games = data.gameId.to_numpy()[ids]
    require(body['thresholds'] == {'longSeconds':1080,'underSeconds':180}, 'R09 eşikleri uyuşmuyor.')
    for model_index, name in enumerate(MODELS):
        metrics = next(m for m in body['models'] if m['model'] == name)
        base = estimates[ids,0,model_index]
        predicted = estimates[ids,variant_index,model_index]
        if variant_index:
            require(metrics['previousVariant'] == VARIANTS[variant_index-1], 'Önceki varyant kimliği hatalı.')
            previous_errors = np.abs(estimates[ids,variant_index-1,model_index] - actual)
            gains = previous_errors - np.abs(predicted-actual)
            close(metrics['previousMaeSeconds'],previous_errors.mean() if n else None)
            gain = gains.mean() if n else None
            close(metrics['incrementalGainSeconds'],gain)
            cluster = pd.Series(gains).groupby(games).sum()
            if len(cluster) > 1:
                cluster -= pd.Series(games).value_counts().reindex(cluster.index).to_numpy()*gain
                radius = 1.95996398454 * np.linalg.norm(cluster) * np.sqrt(len(cluster)/(len(cluster)-1)) / n
                close(metrics['incrementalLow95Seconds'],gain-radius)
                close(metrics['incrementalHigh95Seconds'],gain+radius)
            else:
                close(metrics['incrementalLow95Seconds'],None)
                close(metrics['incrementalHigh95Seconds'],None)
        else:
            require(all(metrics[k] is None for k in ('previousVariant','previousMaeSeconds','incrementalGainSeconds',
                                                      'incrementalLow95Seconds','incrementalHigh95Seconds')),
                    'Başlangıç sürümünde artımlı etki tanımsız olmalı.')
        for cohort, selection_scores in (('actual18Plus',actual),('baseline18Plus',base)):
            keep = selection_scores >= 18*60
            errors = actual[keep] - predicted[keep]
            base_errors = actual[keep] - base[keep]
            count = len(errors)
            reported = metrics['longMinutes'][cohort]
            require(reported['count'] == count and reported['games'] == len(set(games[keep])), '18+ grup paydası hatalı.')
            under,base_under = np.sum(errors >= 3*60),np.sum(base_errors >= 3*60)
            for key, value in [('under180Count',under),('baseUnder180Count',base_under),
                               ('missedSeconds',sum(errors[errors>0])),('meanShortfallSeconds',np.maximum(0,errors).mean() if count else None),
                               ('biasSeconds',-errors.mean() if count else None),('maeSeconds',np.abs(errors).mean() if count else None),
                               ('baseMaeSeconds',np.abs(base_errors).mean() if count else None),
                               ('under180Rate',under/count if count else None),('baseUnder180Rate',base_under/count if count else None)]:
                close(reported[key],value)
            verification['checkedLongCohorts'] += 1


def verify(conn, run_id):
    from r09_features import load_r09
    state = conn.execute('SELECT status,source_run_id,settings FROM ml.h2_comparison_runs WHERE id=%s',(run_id,)).fetchone()
    require(state and state[0]=='completed', 'Tamamlanmış bir R09 koşusu gerekiyor.')
    _,source,settings = state
    require(settings['scope']=='R09' and settings['variantSets']=={'R09':list(VARIANTS)},'Koşu kapsamı uyuşmuyor.')
    expected_reports = {('R09',m,v) for m in MODELS for v in VARIANTS} | {(None,None,None)}
    manifest = conn.execute('SELECT step,model,variant FROM ml.h2_comparison_reports WHERE run_id=%s',(run_id,)).fetchall()
    require(set(manifest)==expected_reports and len(manifest)==len(expected_reports),'Reports yayın dizini eksik.')
    raw = raw_labels(conn,source)
    frames = [load_r09(conn, year, source) for year in YEARS]
    verification = check_q4_features(raw,frames)
    data = expected_forecasts(frames,settings)
    del raw,frames
    predictions,hashes = read_forecasts(conn,run_id,data)
    common = np.isfinite(predictions).all(axis=(1,2)) & data.actualH2Seconds.notna().to_numpy()
    scope_days = {(int(year),date,m) for year,date in set(zip(data.seasonEndYear,data.gameDate)) for m in MODELS}
    checkpoints = conn.execute('SELECT season,day::text,model FROM ml.h2_comparison_days WHERE run_id=%s AND step=%s',
                               (run_id,'R09')).fetchall()
    require(len(checkpoints)==len(scope_days) and set(checkpoints)==scope_days,'Günlük eğitim kaydı eksik.')
    index = dimensions(data)
    cells = {(v,y,g,b,s) for v in VARIANTS for y,g,b,s in index}
    verification.update(checkedLongCohorts=0,verifiedModelCells=0,checkedSliceVariants=0,forecastRows=len(data)*len(MODELS),
                        estimateSlots=predictions.size,completedDayTasks=len(checkpoints))
    published, role_signs = {}, []
    # All critical cohorts and incremental CIs are checked in every published filter combination.
    with conn.transaction(), conn.cursor(name='r09_verify_cells') as cursor:
        cursor.execute('SELECT variant,season,player_group,band,side,metrics FROM ml.h2_comparison_cells '
                       'WHERE run_id=%s AND step=%s',(run_id,'R09'))
        for variant,year,group,band,side,body in cursor:
            cells.remove((variant,year,group,band,side))
            ids = index[year,group,band,side]
            i = VARIANTS.index(variant)
            audit_cell(body, ids, i, data, predictions, common, verification)
            verification['checkedSliceVariants'] += 1
            if (group,band,side)==('all','all','all') or (year,group,band,side) in (
                (0,'starter','1-5','leading'),(0,'bench_zero','21+','trailing')):
                mask = np.zeros(len(data),bool)
                mask[ids] = True
                check_cell(body,predictions[:,i,:],predictions[:,0,:],common,mask,data,verification)
            if (year,group,band,side)==(0,'all','all','all'):
                models = {}
                for row in body['models']:
                    metrics = {key:row[key] for key in ('maeSeconds','biasSeconds','gainSeconds','low95Seconds','high95Seconds',
                              'incrementalGainSeconds','incrementalLow95Seconds','incrementalHigh95Seconds','longMinutes')}
                    ref = next(r for r in body['references'] if r['model']==row['model'] and r['name']=='R05')
                    metrics['pairedR05'] = ref
                    models[row['model']] = metrics
                published[variant] = models
            if (year==0 and variant in ('base','q4') and group in ('starter','bench_played','bench_zero')
                    and band in ('1-5','21+') and side in ('leading','trailing')):
                ridge = next(r for r in body['models'] if r['model']=='ridge')
                actual = ridge['longMinutes']['actual18Plus']
                role_signs.append(dict(group=group, band=band, side=side, variant=variant,
                                       common=body['common'], maeSeconds=ridge['maeSeconds'],
                                       biasSeconds=ridge['biasSeconds'], actual18Plus=actual['count'],
                                       under180Count=actual['under180Count']))
    require(not cells,'Filtrelenmiş sonuç tablosunda eksik hücre var.')
    return dict(runId=str(run_id),sourceRunId=str(source),seasons=list(YEARS),eligiblePlayerGames=len(data),
                commonPlayerGames=int(common.sum()),eligibleGames=int(data.gameId.nunique()),
                commonGames=int(data.gameId[common].nunique()),reportCount=len(manifest),
                trainingCodeHash=settings['trainingCodeHash'],parameters=settings['parameters'],
                forecastSha256ByModel=hashes,verification=verification,overall={v:published[v] for v in VARIANTS},
                ridgeCloseAndWideMargins=sorted(role_signs,key=lambda r: (r['group'],r['band'],r['side'],r['variant'])))


if __name__=='__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--run-id',type=UUID)
    parser.add_argument('--output',type=Path)
    parser.add_argument('--self-test',action='store_true')
    opt = parser.parse_args()
    thresholds_test()
    if not opt.self_test:
        if not opt.run_id or not opt.output:
            parser.error('--run-id ve --output gerekli.')
        with psycopg.connect('',autocommit=True) as connection:
            evidence = verify(connection,opt.run_id)
        opt.output.write_text(json.dumps(evidence,indent=2,ensure_ascii=False)+'\n')
        print(json.dumps(evidence['verification'],ensure_ascii=False))

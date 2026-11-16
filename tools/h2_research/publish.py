"""Publish six research reports from two completed, paired comparison archives.

Run with the h2_comparison Python environment and a libpq connection.
No models are fitted. Training archives and box scores are read only.
"""
import argparse
import hashlib
import io
import json
from pathlib import Path
import sys
import uuid

import numpy as np
import pandas as pd
import psycopg
from psycopg import sql
from psycopg.types.json import Jsonb

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent / "h2_comparison"))
from training.features import SOURCE_SQL, load_season
from training.r09_features import add_q4_history, read_targets
from measure import GROUPS, MODELS, YEARS, metrics
from questions import STUDIES
from relationships import research_relationship


def require(ok, message):
    if not ok:
        raise ValueError(message)


def algorithm_version():
    stamp = hashlib.sha256()
    for name in ("publish.py", "questions.py", "measure.py", "relationships.py"):
        stamp.update((HERE / name).read_bytes())
    return stamp.hexdigest()


def read_run(conn, run_id, studies):
    row = conn.execute("""SELECT source_run_id,settings,requested_settings FROM ml.h2_comparison_runs
                          WHERE id=%s AND status='completed'""", (run_id,)).fetchone()
    require(row is not None, f"Tamamlanmış kaynak çalışma bulunamadı: {run_id}")
    source, settings, requested = row
    require(settings.get('seasonEndYears') == list(YEARS) and settings.get('firstScoredDate') == '2023-01-01'
            and set(settings['parameters']) == set(MODELS), "Kaynak model veya sezon kapsamı geçersiz.")
    require(set(settings['variantSets']) == {s.step for s in studies},
            "Kaynak çalışma beklenen araştırmaları içermiyor.")
    for study in studies:
        arch = settings['variantSets'][study.step]
        require(len(arch) == len(set(arch)) and set(arch) == set(study.parents)
                and study.parents[arch[0]] is None,
                f"{study.step} girdi sürümleri doğrulanamadı.")
    return source, settings


def feature_frame(conn, source, snapshot):
    parts = []
    warm_games = set()
    for year in YEARS:
        frame = load_season(conn, year, source)
        add_q4_history(frame, read_targets(conn, snapshot, year))
        warm_games.update(frame.loc[~frame.isScored, 'gameId'])
        parts.append(frame.loc[frame.isScored].copy())
        print(f"{year} kaynak girdileri doğrulandı.", flush=True)
    frame = pd.concat(parts, ignore_index=True).sort_values(['seasonEndYear', 'gameId', 'playerId'], ignore_index=True)
    require(not frame.duplicated(['seasonEndYear', 'gameId', 'playerId']).any(), "Oyuncu-maç tekilliği bozuldu.")
    require(set(frame.group.unique()).issubset(GROUPS), "Tanınmayan oyuncu grubu.")
    frame['signedMargin'] = frame.margin
    frame['absoluteMargin'] = frame.margin.abs()
    return frame, len(warm_games)


def predictions(conn, run_id, step, variants, frame):
    fields = sql.SQL(',').join(sql.SQL("(predictions->>{})::double precision AS {}").format(
        sql.Literal(v), sql.Identifier('prediction_' + v)) for v in variants)
    query = sql.SQL("""COPY (SELECT season,game_id,player_id,team_id,player_group,actual,h1,margin,{}
                             FROM ml.h2_comparison_rows WHERE run_id=%s AND step=%s AND model=%s
                             ORDER BY season,game_id,player_id) TO STDOUT WITH (FORMAT CSV,HEADER)""").format(fields)
    tensor = np.empty((len(frame), len(variants), len(MODELS)))
    for i, model in enumerate(MODELS):
        stream = io.BytesIO()
        with conn.cursor() as cur, cur.copy(query, (run_id, step, model)) as reader:
            for chunk in reader:
                stream.write(chunk)
        stream.seek(0)
        rows = pd.read_csv(stream)
        require(len(rows) == len(frame), f"{step}/{model} aday sayısı uyuşmuyor.")
        mappings = [('season', 'seasonEndYear'), ('game_id', 'gameId'), ('player_id', 'playerId'),
                    ('team_id', 'teamSeasonId'), ('actual', 'actualH2Seconds'), ('h1', 'h1Seconds'), ('margin', 'margin')]
        for left, right in mappings:
            require(np.array_equal(rows[left].to_numpy(dtype=float), frame[right].to_numpy(dtype=float), equal_nan=True),
                    f"{step}/{model} kaynak uyuşmazlığı: {left}")
        require(np.array_equal(rows.player_group.to_numpy(), frame.group.to_numpy()), f"{step}/{model} rolü uyuşmuyor.")
        values = rows[['prediction_' + v for v in variants]].to_numpy(dtype=float)
        require(np.all(np.isnan(values) | ((values >= 0) & (values <= 1440))), "Tahmin aralığı geçersiz.")
        tensor[:, :, i] = values
    return tensor


def same_number(value, archived):
    return value is None and archived is None or (
        value is not None and archived is not None and np.isclose(value, archived, atol=1e-6, rtol=1e-9))


def compare_archive(cell, variant_archive):
    for effect in cell['variantEffects']:
        item = variant_archive.get(effect['variant'])
        if item is None:
            require(cell['eligible'] == 0, "Kaynak arşivde gerekli filtre eksik.")
            continue
        eligible, common, games, models = item
        require((cell['eligible'], cell['common'], cell['games']) == (eligible, common, games), "Kapsam uyuşmuyor.")
        original = models[cell['model']]
        for name in ('maeSeconds', 'gainSeconds', 'low95Seconds', 'high95Seconds'):
            require(same_number(effect[name], original[name]), f"Kaynak {cell['model']}/{effect['variant']}/{name} uyuşmuyor: {effect[name]} / {original[name]}.")


def report_slices(conn, run, study, variants, frame):
    tensor = predictions(conn, run, study.step, variants, frame)
    common = np.isfinite(tensor).all(axis=(1, 2)) & frame.actualH2Seconds.notna().to_numpy()
    years, groups = frame.seasonEndYear.to_numpy(), frame.group.to_numpy()
    archive = {}
    for variant, year, group, body in conn.execute("""
        SELECT variant,season,player_group,metrics FROM ml.h2_comparison_cells
        WHERE run_id=%s AND step=%s AND band='all' AND side='all'
    """, (run, study.step)):
        archive.setdefault((year, group), {})[variant] = (
            body['eligible'], body['common'], body['games'], {r['model']: r for r in body['models']})
    slices = {}
    for year in (0, *YEARS):
        in_season = years == year if year else np.ones(len(frame), dtype=bool)
        for group in ('all', *GROUPS):
            selected = in_season if group == 'all' else in_season & (groups == group)
            ix = np.flatnonzero(selected & common)
            eligible = int(selected.sum())
            cohort = frame.iloc[ix]
            target = cohort.actualH2Seconds.to_numpy(dtype=float)
            game = cohort.gameId.to_numpy()
            relationship = research_relationship(study.step, cohort)
            for i, model in enumerate(MODELS):
                data = metrics(study, model, variants, tensor[ix, :, i], target, game)
                data.update(eligible=eligible, common=len(ix), games=len(np.unique(game)), relationship=relationship)
                compare_archive(data, archive.get((year, group), {}))
                slices[(model, year, group)] = data
    return slices


def format_number(n, decimals=2):
    return f'{n:,.{decimals}f}'.replace(',', ' ').replace('.', ',').replace(' ', '.')


def feature_evidence(slices, first, second):
    def gain(model, year):
        rows = {v['variant']: v['maeSeconds'] for v in slices[model, year, 'all']['variantEffects']}
        return rows[second] - rows[first]
    pooled = [gain(m, 0) for m in MODELS]
    better_seasons = sum(gain(m, y) > 0 for m in MODELS for y in YEARS)
    return (f"Dört modelin {sum(g>0 for g in pooled)} tanesinde ortalama mutlak hata azaldı. "
            f"Ölçülen kazanım {format_number(min(pooled))} ile {format_number(max(pooled))} saniye arasında. "
            f"16 model-sezon karşılaştırmasının {better_seasons} tanesinde kazanım pozitif.")


def document(study, run, source, snapshot, settings, versions, variants, slices, frame, warm_games):
    pooled = [slices[m, 0, 'all'] for m in MODELS]
    first = pooled[0]
    summary = feature_evidence(slices, study.primary, variants[0])
    relationship = first['relationship']
    candidates = []
    for c in study.candidates:
        candidates.append(dict(feature=c.feature, status=c.status, reason=feature_evidence(slices, c.variant, c.comparator),
                               hypothesis=c.hypothesis, variant=c.variant, comparator=c.comparator))
    return dict(question=study.question, primaryVariant=study.primary, baseVariant=variants[0],
                featureLabel=relationship['featureLabel'], featureUnit=relationship['unit'], method=study.interpretation,
                summary=summary, findings=[study.interpretation], candidates=candidates,
                sources=dict(comparisonRunId=str(run), comparisonReportId=str(run), sourceRunId=str(source),
                             snapshotRunId=str(snapshot), featureVersion=settings['trainingCodeHash'], **versions),
                scope=dict(seasons=list(YEARS), firstScoredDate='2023-01-01', lastScoredDate=frame.gameDate.max(),
                           eligible=first['eligible'], common=first['common'], games=first['games'],
                           eligibleGames=int(frame.gameId.nunique()), warmupGames=warm_games,
                           excludedFromCommon=first['eligible'] - first['common']),
                calibrationMethod="Tahminler 0–24 dakika boyunca sabit ikişer dakikalık aralıklara ayrılır. Her aralıkta aynı oyuncu-maçların tahmin ve gerçekleşen ortalaması gösterilir.",
                uncertaintyMethod="Eşlenmiş MAE kazanımı ve kalibrasyonun imzalı hatası için maç bazında kümelenmiş yaklaşık %95 aralık kullanılır. İkiden az maçta aralık hesaplanmaz.",
                trainedThrough="Tahminler aynı sezonun önceki günleriyle günlük eğitim almış kaynak modellerden gelir.")


def get_publication(comparison, r09, version):
    namespace = uuid.uuid5(uuid.NAMESPACE_URL, "nba-bet-motor/h2-minutes/research")
    return uuid.uuid5(namespace, f"{comparison}/{r09}/{version}")


def make_reports(conn, comparison, r09, version):
    source, legacy_settings = read_run(conn, comparison, STUDIES[:5])
    source09, settings09 = read_run(conn, r09, STUDIES[5:])
    require(source == source09, "Karşılaştırmalar farklı R08 veri zincirini kullanıyor.")
    lineage = conn.execute(SOURCE_SQL, (source,)).fetchone()
    require(lineage is not None, "Kaynak zinciri bulunamadı.")
    foul, deviation, trend, snapshot = lineage[:4]
    frame, warm_games = feature_frame(conn, source, snapshot)
    publication_id = get_publication(comparison, r09, version)
    reports = []
    for study in STUDIES:
        run, settings = (r09, settings09) if study.step == 'R09' else (comparison, legacy_settings)
        variants = settings['variantSets'][study.step]
        slices = report_slices(conn, run, study, variants, frame)
        source_versions = dict(foulRunId=str(foul), deviationRunId=str(deviation), trendRunId=str(trend),
                               researchVersion=version)
        doc = document(study, run, source, snapshot, settings, source_versions, variants, slices, frame, warm_games)
        report_id = uuid.uuid5(publication_id, study.question_id)
        reports.append((report_id, publication_id, study, run, doc, slices))
        print(f"{study.question_id}: {doc['scope']['common']} ortak oyuncu-maç doğrulandı.", flush=True)
    return reports


def write_archive(conn, reports):
    # A publication is all six reports plus all slices. Concurrent retries share one namespace lock.
    publication_id = reports[0][1]
    conn.execute("SELECT pg_advisory_xact_lock(hashtextextended(%s,0))", (str(publication_id),))
    for report_id, publication_id, study, run, doc, slices in reports:
        require(len(slices) == 4 * 5 * 5, "Yayında eksik filtre var.")
        title = f"R10 · {study.question_id} · {study.title}"
        conn.execute("""INSERT INTO ml.h2_research_reports
                    (id,publication_id,question_id,step,source_run_id,title,document)
                    VALUES (%s,%s,%s,%s,%s,%s,%s)
                    ON CONFLICT(id) DO NOTHING""",
                     (report_id, publication_id, study.question_id, study.step, run, title, Jsonb(doc)))
        inserted = conn.execute("SELECT document=%s AND source_run_id=%s AND title=%s FROM ml.h2_research_reports WHERE id=%s",
                                (Jsonb(doc), run, title, report_id)).fetchone()
        require(inserted == (True,), "Aynı yayın kimliği farklı belgeyle eşleşiyor.")
        with conn.cursor() as cur:
            cur.executemany("""INSERT INTO ml.h2_research_slices(report_id,model,season,player_group,metrics)
                            VALUES (%s,%s,%s,%s,%s) ON CONFLICT DO NOTHING""",
                            [(report_id, *key, Jsonb(data)) for key, data in slices.items()])
        # Compare complete saved bodies as well as the key count before the transaction commits.
        saved = {(m, s, g): value for m, s, g, value in conn.execute(
            "SELECT model,season,player_group,metrics FROM ml.h2_research_slices WHERE report_id=%s", (report_id,))}
        require(saved == slices, "Kayıtlı sayısal sonuçlar yeniden üretilen sonuçlarla uyuşmuyor.")


def evidence(reports):
    out = []
    for report_id, _, study, run, doc, slices in reports:
        pooled = {m: {k: slices[m, 0, 'all'][k] for k in ('maeSeconds','biasSeconds','gainSeconds','low95Seconds','high95Seconds')}
                  for m in MODELS}
        out.append(dict(id=str(report_id), questionId=study.question_id, step=study.step, scope=doc['scope'],
                        comparisonRunId=str(run), primaryVariant=study.primary, models=pooled))
    return dict(publicationId=str(reports[0][1]), sourceVersion=reports[0][4]['sources']['researchVersion'],
                reports=out, slices=sum(len(r[-1]) for r in reports), calibrationBins=sum(
                    len(cell['calibration']) for rep in reports for cell in rep[-1].values()))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--comparison', required=True, type=uuid.UUID, help='R04–R08 karşılaştırma kimliği')
    parser.add_argument('--r09', required=True, type=uuid.UUID, help='R09 karşılaştırma kimliği')
    parser.add_argument('--publish', action='store_true', help='Altı raporu tek işlemde Reports’a ekler')
    parser.add_argument('--proof', type=Path, help='Özet doğrulama dosyası')
    args = parser.parse_args()
    version = algorithm_version()
    with psycopg.connect(autocommit=True) as conn:
        # Both sources must come from one immutable, completed archive lineage.
        with conn.transaction():
            conn.execute('SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY')
            reports = make_reports(conn, args.comparison, args.r09, version)
        if args.publish:
            with conn.transaction():
                write_archive(conn, reports)
    result = evidence(reports)
    if args.proof:
        args.proof.write_text(json.dumps(result, ensure_ascii=False, allow_nan=False, indent=2) + '\n', encoding='utf-8')
    print(json.dumps({'publicationId':result['publicationId'],'reports':len(reports),'slices':result['slices']}))


if __name__ == '__main__':
    main()

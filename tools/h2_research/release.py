"""Official R10 publication CLI. Verify the local training code before reconstructing any historical features."""
import argparse
import json
from pathlib import Path
import uuid

import psycopg

from publish import algorithm_version, evidence, make_reports, require, write_archive
from training import r09_worker, worker


def verify_manifest(run_id, source, requested, archived, factory):
    # These are the same per-study settings builders and hashes used when fitting each daily model.
    expected = json.loads(json.dumps(factory(requested, source)))
    changed = sorted(k for k in set(expected) | set(archived) if expected.get(k) != archived.get(k))
    require(not changed and set(expected) == set(archived),
            f"{run_id}: yerel eğitim manifesti arşivle eşleşmiyor ({', '.join(changed)}).")


def verify_sources(conn, comparison, r09):
    for run_id, engine in ((comparison, worker), (r09, r09_worker)):
        row = conn.execute("""SELECT source_run_id,requested_settings,settings
                              FROM ml.h2_comparison_runs WHERE id=%s AND status='completed'""", (run_id,)).fetchone()
        require(row is not None, f"Tamamlanmış kaynak çalışma bulunamadı: {run_id}")
        verify_manifest(run_id, *row, engine.settings)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--comparison', required=True, type=uuid.UUID, help='R04–R08 karşılaştırma kimliği')
    parser.add_argument('--r09', required=True, type=uuid.UUID, help='R09 karşılaştırma kimliği')
    parser.add_argument('--proof', type=Path, help='Özet doğrulama dosyası')
    parser.add_argument('--publish', action='store_true', help='Raporları doğrulama sonrasında tek işlemde yayımlar')
    args = parser.parse_args()
    with psycopg.connect(autocommit=True) as conn:
        with conn.transaction():
            conn.execute('SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY')
            verify_sources(conn, args.comparison, args.r09)
            reports = make_reports(conn, args.comparison, args.r09, algorithm_version())
        if args.publish:
            with conn.transaction():
                write_archive(conn, reports)
    summary = evidence(reports)
    if args.proof:
        args.proof.write_text(json.dumps(summary, ensure_ascii=False, allow_nan=False, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(dict(publicationId=summary['publicationId'], reports=len(reports), slices=summary['slices'])))


if __name__ == '__main__':
    main()

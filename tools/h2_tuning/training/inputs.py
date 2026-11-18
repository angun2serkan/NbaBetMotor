"""Use the versioned R12 input features with independent per-set training eligibility."""
from concurrent.futures import ProcessPoolExecutor
from hashlib import sha256
import json
from pathlib import Path
import sys

from design import ABLATION, FULL
import psycopg

# R12 preparation is imported by its path. The pinned feature calculations are shared.
import importlib.util
spec = importlib.util.spec_from_file_location("r12_inputs", ABLATION / "training" / "inputs.py")
r12_inputs = importlib.util.module_from_spec(spec)
spec.loader.exec_module(r12_inputs)
YEARS = (2023, 2024, 2025, 2026)


def source_info(conn, report):
    row = conn.execute("""SELECT p.source_allocation_id,a.document->'sources',p.document->'verification'
        FROM ml.h2_published_ablation_reports p JOIN ml.h2_allocation_reports a ON a.id=p.source_allocation_id
        WHERE p.id=%s""", (report,)).fetchone()
    if row is None:
        raise ValueError("Yayımlanmış R12 kaynak raporu gerekli.")
    allocation, sources, verification = row
    sources = dict(sources, ablationReportId=str(report), allocationReportId=str(allocation))
    return allocation, sources, verification


def prepare_one(root, year, sources, expected, cached_inputs):
    destination = root / "inputs" / f"{year}.pkl"
    note = destination.with_suffix(".json")
    original_sources = {k:v for k,v in sources.items() if k not in ("ablationReportId", "allocationReportId")}
    identity = {"year": year, "sources": sources}
    if note.exists() and destination.exists():
        saved = json.loads(note.read_text())
        if saved["identity"] == identity and saved["sha256"] == sha256(destination.read_bytes()).hexdigest() == expected:
            return
    source = cached_inputs / f"{year}.pkl" if cached_inputs else None
    if source and source.exists() and sha256(source.read_bytes()).hexdigest() == expected:
        destination.write_bytes(source.read_bytes())
    else:
        # Same source replay and feature order must reproduce the pinned R12 frame.
        r12_inputs.prepare_one(root, year, original_sources, r12_inputs.input_signature())
    digest = sha256(destination.read_bytes()).hexdigest()
    if digest != expected:
        raise ValueError("Yeniden üretilen R12 girdileri yayımlanmış içerik özetiyle farklı.")
    note.write_text(json.dumps(dict(identity=identity, sha256=digest)))
    print(year, "R12 girdi özeti doğrulandı", flush=True)


def prepare(root, report, cached_inputs=None):
    (root / "inputs").mkdir(parents=True, exist_ok=True)
    with psycopg.connect() as conn:
        _, sources, verification = source_info(conn, report)
    with ProcessPoolExecutor(max_workers=2) as executor:
        tasks = [executor.submit(prepare_one, root, year, sources, verification["inputSha256"][str(year)], cached_inputs)
                 for year in YEARS]
        for task in tasks:
            task.result()

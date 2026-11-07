"""Run durable cleanup checks in fresh synthetic PostgreSQL databases only.

Build the verification project first. Connection credentials are read internally
from the local application configuration and are never printed. No installed
NBA/ML schema or user rows are read, copied, migrated or deleted by this runner.
"""
from pathlib import Path
import json
import os
import shutil
import subprocess
import sys
import time
import uuid
from datetime import datetime, timezone

stage = Path(__file__).resolve().parent
server = stage.parents[1]
source = json.loads((server / "src/NbaBetMotor.Api/appsettings.json").read_text())["ConnectionStrings"]["NbaBetMotor"]
fields = {key.strip().lower(): value.strip() for part in source.split(";") if part.strip()
          for key, value in [part.split("=", 1)]}
for key, value in fields.items():
    if len(value) >= 2 and value[0] in ("'", '"') and value[-1] == value[0]:
        fields[key] = value[1:-1].replace(value[0] * 2, value[0])
psql = shutil.which("psql")
if not psql:
    raise RuntimeError("PostgreSQL psql must be available on PATH.")
environment = os.environ.copy()
environment["PGPASSWORD"] = fields.get("password", "")
environment["PGCONNECT_TIMEOUT"] = "5"
arguments = ["-h", fields["host"], "-p", fields.get("port", "5432"), "-U", fields["username"]]
database = "nba_scrape_workflow_test_cleanup_seed_" + uuid.uuid4().hex[:10]


def redact(text):
    for secret in (source, fields.get("password")):
        if secret:
            text = text.replace(secret, "[redacted]")
    return text


def query(sql):
    result = subprocess.run([psql, "-X", "-w", "-v", "ON_ERROR_STOP=1", *arguments,
                             "-d", fields["database"], "-c", sql], env=environment,
                            capture_output=True, text=True, timeout=15)
    if result.returncode:
        raise RuntimeError("Disposable cleanup database setup/removal failed: " + redact(result.stderr)[-3000:])


created = False
try:
    query("CREATE DATABASE " + database + " TEMPLATE template0")
    created = True
    test_environment = os.environ.copy()
    parts = [part for part in source.split(";") if part.strip()
             and part.split("=", 1)[0].strip().lower() not in ("database", "initial catalog")]
    test_environment["NBA_SCRAPE_TEST_CONNECTION_STRING"] = ";".join(parts) + ";Database=" + database
    test_environment["NBA_CLEANUP_REPORT"] = os.environ.get("NBA_CLEANUP_REPORT", str(server / "docs/verification/historical-cleanup-jobs.json"))
    if sys.argv[1:] not in ([], ["--regressions"]):
        raise RuntimeError("Choose no argument for durable checks or --regressions for affected regression suites.")
    mode = "--historical-cleanup-regressions-only" if "--regressions" in sys.argv else "--historical-cleanup-only"
    command = ["dotnet", str(stage / "bin/Debug/net8.0/NbaBetMotor.Scraping.Verification.dll"), mode]
    started = time.monotonic()
    result = subprocess.run(command, env=test_environment, capture_output=True, text=True, timeout=600)
    if result.returncode:
        raise RuntimeError("Durable cleanup verification failed: " + redact(result.stdout + result.stderr)[-16000:])
    output = redact(result.stdout).strip()
    print(output)
    if "--regressions" in sys.argv:
        report = {"reportVersion": "historical-cleanup-regressions-v1", "passed": True,
                  "generatedAtUtc": datetime.now(timezone.utc).isoformat(),
                  "elapsedSeconds": time.monotonic() - started,
                  "isolation": "Fresh prefixed disposable PostgreSQL databases; synthetic fixtures only.",
                  "results": [line for line in output.splitlines() if "verification passed" in line.lower()]}
        (server / "docs/verification/historical-cleanup-regressions.json").write_text(json.dumps(report, indent=2) + "\n")
finally:
    if created:
        query("DROP DATABASE " + database + " WITH (FORCE)")
        print("Disposable cleanup parent database removed; no real cleanup was started.")

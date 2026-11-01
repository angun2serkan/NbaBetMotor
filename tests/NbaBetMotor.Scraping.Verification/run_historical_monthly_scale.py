"""Measure controlled seven/31-day paths in fresh processes and disposable databases.

From server (build first):
    python3 tests/NbaBetMotor.Scraping.Verification/run_historical_monthly_scale.py

The configured application database supplies schema and read-only preservation evidence.
Only synthetic data is seeded. No connection value is written to the measurement report.
"""

from __future__ import annotations

import argparse
from datetime import date, datetime, timezone
import json
import math
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import uuid

# Import only pure parsing/hash functions; the weekly runner's main guard prevents DB work.
sys.dont_write_bytecode = True
from run_historical_weekly_pilot import connection_parts, digest, field_value


STAGE = Path(__file__).resolve().parent
SERVER = STAGE.parents[1]
PREFIX = "nba_scrape_workflow_test_monthly_"
CASES = (("l7", "legacy", 7), ("s7", "shared", 7), ("s31", "shared", 31), ("l31", "legacy", 31))
HASH = re.compile(r"[a-f0-9]{64}\Z")


def finite_number(value: object) -> bool:
    return type(value) in (int, float) and math.isfinite(value)


def validate_worker(value: object, path_kind: str, day_count: int) -> dict:
    """Reject partial/wrong-cohort evidence before it can be published as a successful trial."""
    if not isinstance(value, dict) or value.get("reportVersion") != "historical-monthly-scale-worker-v1":
        raise RuntimeError("A scale worker returned an unsupported report contract.")
    if value.get("pathKind") != path_kind or value.get("dayCount") != day_count:
        raise RuntimeError("A scale worker report belongs to another measurement cohort.")
    attestation = value.get("equality", {})
    if attestation.get("passed") is not True or type(attestation.get("checks")) is not int or attestation["checks"] < 1:
        raise RuntimeError("A scale worker did not attest successful internal checks.")
    scope = value.get("scope", {})
    if scope.get("seasonEndYear") != 2024 or scope.get("fromDate") != "2024-01-01" or scope.get("toDate") != f"2024-01-{day_count:02d}":
        raise RuntimeError("A scale worker returned the wrong historical date scope.")
    expected = 179 if day_count == 7 else 803
    if scope.get("expectedPlayerDays") != expected:
        raise RuntimeError("The scale worker's declared player-day universe changed.")
    rows = value.get("rowSemanticDigests")
    if not isinstance(rows, list) or len(rows) != expected:
        raise RuntimeError("The scale worker omitted or added player-day semantic evidence.")
    identities = []
    for row in rows:
        if not isinstance(row, dict) or not HASH.fullmatch(str(row.get("hash", ""))):
            raise RuntimeError("The scale worker returned invalid semantic digest evidence.")
        player = row.get("playerId")
        if type(player) is not int or player <= 0:
            raise RuntimeError("The scale worker returned an invalid player identity.")
        try:
            cutoff = date.fromisoformat(row["date"])
        except (KeyError, ValueError, TypeError):
            raise RuntimeError("The scale worker returned an invalid player-day cutoff.") from None
        if cutoff.year != 2024 or cutoff.month != 1 or not 1 <= cutoff.day <= day_count:
            raise RuntimeError("A scale worker player-day escaped its selected date scope.")
        identities.append((row["date"], player))
    if len(set(identities)) != expected or identities != sorted(identities):
        raise RuntimeError("Scale worker player-day identities are duplicate or not chronological.")
    prefixes = value.get("rawPrefixDigests")
    expected_dates = {f"2024-01-{day:02d}" for day in range(1, day_count + 1)}
    if not isinstance(prefixes, dict) or set(prefixes) != expected_dates or any(not HASH.fullmatch(str(v)) for v in prefixes.values()):
        raise RuntimeError("A scale worker returned incomplete frozen-prefix evidence.")
    if not HASH.fullmatch(str(value.get("semanticDigestAggregate", ""))):
        raise RuntimeError("A scale worker returned an invalid aggregate semantic digest.")
    aggregate = value.get("productionAggregate")
    if not isinstance(aggregate, dict) or not finite_number(aggregate.get("elapsedMilliseconds")) or aggregate["elapsedMilliseconds"] < 0:
        raise RuntimeError("A scale worker returned no valid measured production phase.")
    counts = aggregate.get("commands", {})
    for name in ("commands", "selectCommands", "writeCommands", "otherCommands", "commandTextUtf8Bytes"):
        if type(counts.get(name)) is not int or counts[name] < 0:
            raise RuntimeError("A scale worker returned invalid command counters.")
    memory = aggregate.get("memory", {})
    for name in ("allocatedBytes", "managedHeapAtStartBytes", "managedHeapAtEndBytes", "sampledManagedHeapPeakBytes", "sampleCount"):
        if type(memory.get(name)) is not int or memory[name] < 0:
            raise RuntimeError("A scale worker returned invalid managed-memory evidence.")
    if memory["sampleCount"] < 1:
        raise RuntimeError("A scale worker returned no memory samples.")
    storage_keys = None
    for envelope in ("before", "after", "delta"):
        tables = value.get(envelope, {}).get("tables")
        if not isinstance(tables, dict) or len(tables) != 22:
            raise RuntimeError("A scale worker omitted the full ML storage inventory.")
        if storage_keys is not None and set(tables) != storage_keys:
            raise RuntimeError("A scale worker changed its storage inventory within a cohort.")
        storage_keys = set(tables)
        for sizes in tables.values():
            if not isinstance(sizes, dict) or any(type(sizes.get(field)) is not int for field in ("rows", "rowJsonUtf8Bytes", "relationBytes")):
                raise RuntimeError("A scale worker returned invalid storage measurements.")
    return value


def compare_workers(workers: dict[str, dict]) -> dict:
    pairs = {}
    for days in (7, 31):
        legacy, shared = workers[f"l{days}"], workers[f"s{days}"]
        if legacy["rowSemanticDigests"] != shared["rowSemanticDigests"] or legacy["semanticDigestAggregate"] != shared["semanticDigestAggregate"]:
            raise RuntimeError(f"Legacy/shared exact semantic parity failed for the {days}-day scope.")
        if legacy["rawPrefixDigests"] != shared["rawPrefixDigests"]:
            raise RuntimeError(f"Legacy/shared frozen input parity failed for the {days}-day scope.")
        if legacy["immutableReference"] != shared["immutableReference"]:
            raise RuntimeError(f"Legacy/shared immutable reference/profile identity differs for {days} days.")
        pairs[str(days)] = {"passed": True, "playerDays": len(legacy["rowSemanticDigests"]),
            "semanticDigestAggregate": shared["semanticDigestAggregate"], "rawPrefixDigestAggregate": digest(shared["rawPrefixDigests"])}
    subset = {}
    for kind in ("l", "s"):
        week, month = workers[kind + "7"], workers[kind + "31"]
        first_week = [row for row in month["rowSemanticDigests"] if row["date"] <= "2024-01-07"]
        prefixes = {key: value for key, value in month["rawPrefixDigests"].items() if key <= "2024-01-07"}
        if first_week != week["rowSemanticDigests"] or prefixes != week["rawPrefixDigests"] or month["immutableReference"] != week["immutableReference"]:
            raise RuntimeError("The monthly workload changed the already fixed first-week history.")
        subset[week["pathKind"]] = True
    return {"passed": True, "legacySharedByDayCount": pairs, "firstWeekUnchangedWithinMonth": subset}


def summarize_worker(worker: dict) -> dict:
    phase, delta = worker["productionAggregate"], worker["delta"]
    count = worker["scope"]["expectedPlayerDays"]
    return {"dayCount": worker["dayCount"], "playerDays": count,
        "productionMilliseconds": phase["elapsedMilliseconds"], "productionCommands": phase["commands"],
        "productionMemory": phase["memory"],
        "storageDelta": {"rows": sum(v["rows"] for v in delta["tables"].values()),
            "rowJsonUtf8Bytes": sum(v["rowJsonUtf8Bytes"] for v in delta["tables"].values()),
            "relationBytes": sum(v["relationBytes"] for v in delta["tables"].values()),
            "rawObservationPayloadUtf8Bytes": delta["rawObservationPayloadUtf8Bytes"],
            "dailyResultPayloadUtf8Bytes": delta["dailyResultPayloadUtf8Bytes"]},
        "observedPerPlayerDay": {"productionMilliseconds": phase["elapsedMilliseconds"] / count,
            "efCommands": phase["commands"]["commands"] / count,
            "storageRelationBytes": sum(v["relationBytes"] for v in delta["tables"].values()) / count}}


def safe_ratio(month: int | float | None, week: int | float | None) -> float | None:
    return month / week if finite_number(month) and finite_number(week) and week != 0 else None


def growth(week: dict, month: dict) -> dict:
    a, b = summarize_worker(week), summarize_worker(month)
    return {"playerDaysRatio": b["playerDays"] / a["playerDays"],
        "productionTimeRatio": safe_ratio(b["productionMilliseconds"], a["productionMilliseconds"]),
        "efCommandRatio": safe_ratio(b["productionCommands"]["commands"], a["productionCommands"]["commands"]),
        "relationStorageRatio": safe_ratio(b["storageDelta"]["relationBytes"], a["storageDelta"]["relationBytes"]),
        "rawPayloadRatio": safe_ratio(b["storageDelta"]["rawObservationPayloadUtf8Bytes"], a["storageDelta"]["rawObservationPayloadUtf8Bytes"]),
        "allocatedBytesRatio": safe_ratio(b["productionMemory"]["allocatedBytes"], a["productionMemory"]["allocatedBytes"]),
        "sampledManagedHeapPeakRatio": safe_ratio(b["productionMemory"]["sampledManagedHeapPeakBytes"], a["productionMemory"]["sampledManagedHeapPeakBytes"]),
        "sampledWorkingSetPeakRatio": safe_ratio(b["productionMemory"].get("sampledWorkingSetPeakBytes"), a["productionMemory"].get("sampledWorkingSetPeakBytes"))}


def archived_weekly_summary() -> dict | None:
    path = SERVER / "docs/verification/historical-weekly-pilot.json"
    if not path.is_file():
        return None
    old = json.loads(path.read_text())
    pilot = old["pilot"]
    result = {"reportVersion": old["reportVersion"], "generatedAtUtc": old["generatedAtUtc"],
        "sourceCatalogGames": pilot["scope"]["frozenCatalogGames"], "playerDays": pilot["scope"]["playerDays"],
        "memoryMeasured": False, "paths": {}}
    for kind in ("legacy", "shared"):
        measured = pilot[kind]
        result["paths"][kind] = {"productionMilliseconds": sum(phase["elapsedMilliseconds"] for phase in measured["phases"][:2]),
            "efCommands": sum(phase["commands"]["commands"] for phase in measured["phases"][:2]),
            "relationStorageDeltaBytes": sum(table["relationBytes"] for table in measured["delta"]["tables"].values())}
    result["comparability"] = "Archival Step18 context only: 48-game source, legacy retained capture/results, no memory sampling; use the fresh controlled 7-day cohorts below for scale ratios."
    return result


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=SERVER / "docs/verification/historical-monthly-scale.json")
    parser.add_argument("--worker-timeout-seconds", type=int, default=600)
    args = parser.parse_args()
    if not 30 <= args.worker_timeout_seconds <= 3600:
        parser.error("--worker-timeout-seconds must be between 30 and 3600.")
    binary = STAGE / "bin/Debug/net8.0/NbaBetMotor.Scraping.Verification.dll"
    if not binary.is_file():
        raise RuntimeError("Build NbaBetMotor.sln before running the monthly scale measurement.")
    psql, pg_dump, dotnet = (shutil.which(name) for name in ("psql", "pg_dump", "dotnet"))
    if not all((psql, pg_dump, dotnet)):
        raise RuntimeError("PostgreSQL psql/pg_dump and dotnet must be available on PATH.")
    source = json.loads((SERVER / "src/NbaBetMotor.Api/appsettings.json").read_text())["ConnectionStrings"]["NbaBetMotor"]
    parts = connection_parts(source)
    fields = {part.split("=", 1)[0].strip().lower(): field_value(part.split("=", 1)[1]) for part in parts}
    source_database = fields.get("database", fields.get("initial catalog"))
    host = fields.get("host", fields.get("server"))
    username = fields.get("username", fields.get("user id", fields.get("user name")))
    password = fields.get("password", fields.get("pwd", ""))
    if not source_database or not host or not username:
        raise RuntimeError("The configured connection must include host, database and username.")
    env = os.environ.copy()
    env.update(PGPASSWORD=password, PGCONNECT_TIMEOUT="5")
    connection_args = ["-h", host, "-p", fields.get("port", "5432"), "-U", username]

    def sanitize(value: str) -> str:
        for secret in (source, password, host, username):
            if secret:
                value = value.replace(secret, "[redacted]")
        return value

    def query(database: str, sql: str, timeout: int = 60) -> str:
        try:
            result = subprocess.run([psql, "-X", "-A", "-t", "-w", "-v", "ON_ERROR_STOP=1", *connection_args,
                "-d", database, "-c", sql], env=env, capture_output=True, text=True, timeout=timeout)
        except (subprocess.TimeoutExpired, OSError) as error:
            raise RuntimeError("PostgreSQL scale operation failed: " + sanitize(str(error))) from None
        if result.returncode:
            raise RuntimeError("PostgreSQL scale operation failed: " + sanitize(result.stderr)[-2000:])
        return result.stdout.strip()

    def inventory(database: str) -> dict:
        result = json.loads(query(database, """SELECT jsonb_build_object(
          'nba',(SELECT coalesce(jsonb_agg(table_name ORDER BY table_name),'[]') FROM information_schema.tables
                 WHERE table_schema='nba' AND table_type='BASE TABLE' AND table_name<>'__EFMigrationsHistory'),
          'ml',(SELECT coalesce(jsonb_agg(table_name ORDER BY table_name),'[]') FROM information_schema.tables
                WHERE table_schema='ml' AND table_type='BASE TABLE'))::text;"""))
        if not result["nba"] or any(not re.fullmatch(r"[a-z_]+", name) for names in result.values() for name in names):
            raise RuntimeError("Unexpected database table inventory.")
        return result

    def fingerprints(database: str, tables: dict) -> dict:
        return {f"{schema}.{table}": query(database,
            "SELECT count(*)::text||':'||md5(coalesce(string_agg(row_hash,'' ORDER BY row_hash),'')) "
            f"FROM (SELECT md5(to_jsonb(t)::text) row_hash FROM {schema}.{table} t) rows;")
            for schema, names in tables.items() for table in names}

    def inspect_evidence(value: object) -> None:
        if isinstance(value, dict):
            for name, nested in value.items():
                if name.lower().replace("_", "") in ("connectionstring", "password", "pwd", "host", "hostname", "username", "userid"):
                    raise RuntimeError("A scale worker report contains connection fields.")
                inspect_evidence(nested)
        elif isinstance(value, list):
            for nested in value:
                inspect_evidence(nested)
        elif isinstance(value, str) and any(secret and secret in value for secret in (source, password)):
            raise RuntimeError("A scale worker report contains connection information.")

    history_sql = '''SELECT coalesce(jsonb_agg(to_jsonb(h) ORDER BY h."MigrationId"),'[]')::text FROM nba."__EFMigrationsHistory" h;'''
    views_sql = """SELECT coalesce(jsonb_agg(jsonb_build_object('schema',n.nspname,'name',c.relname,
       'definition',pg_get_viewdef(c.oid,true)) ORDER BY n.nspname,c.relname),'[]')::text
       FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
       WHERE n.nspname IN ('nba','ml') AND c.relkind IN ('v','m');"""
    before_inventory = inventory(source_database)
    before_rows = fingerprints(source_database, before_inventory)
    before_history = json.loads(query(source_database, history_sql))
    before_views = json.loads(query(source_database, views_sql))
    base = PREFIX + uuid.uuid4().hex[:12]
    if not re.fullmatch(PREFIX + r"[a-f0-9]{12}", base) or len(base + "_s31") > 63:
        raise RuntimeError("The generated disposable database name is invalid.")
    artifact_dir = Path(tempfile.mkdtemp(prefix="nba-monthly-scale-"))
    fixture_file = artifact_dir / "fixture.json"
    removed, created, workers, clone_proof = [], False, {}, {}
    failure, cleanup_failures, preservation = None, [], {}
    filtered = [part for part in parts if part.split("=", 1)[0].strip().lower() not in ("database", "initial catalog")]

    def run_child(database: str, arguments: list[str], report_path: Path | None = None) -> None:
        child_env = os.environ.copy()
        child_env["NBA_SCRAPE_TEST_CONNECTION_STRING"] = ";".join(filtered) + ";Database=" + database
        child_env["NBA_MONTHLY_SCALE_FIXTURE"] = str(fixture_file)
        child_env.pop("NBA_MONTHLY_SCALE_REPORT", None)
        if report_path:
            child_env["NBA_MONTHLY_SCALE_REPORT"] = str(report_path)
        try:
            result = subprocess.run([dotnet, str(binary), *arguments], cwd=SERVER, env=child_env,
                capture_output=True, text=True, timeout=args.worker_timeout_seconds)
        except subprocess.TimeoutExpired:
            raise RuntimeError("The isolated monthly scale child exceeded its timeout.") from None
        if result.returncode:
            raise RuntimeError("Monthly scale child failed (exit " + str(result.returncode) + ").\n" + sanitize(result.stderr)[-10000:])
        for line in result.stdout.splitlines():
            if "verification passed" in line.lower():
                print(sanitize(line), flush=True)

    try:
        schema = subprocess.run([pg_dump, "--schema-only", "--schema=nba", "--schema=ml", "--no-owner", "--no-privileges",
            "-w", *connection_args, "-d", source_database], env=env, capture_output=True, text=True, timeout=60)
        if schema.returncode:
            raise RuntimeError("Reading the installed schema failed: " + sanitize(schema.stderr)[-1500:])
        schema_file = artifact_dir / "schema.sql"
        schema_file.write_text(schema.stdout)
        query(source_database, f"CREATE DATABASE {base} TEMPLATE template0;")
        created = True
        restored = subprocess.run([psql, "-X", "-w", "-v", "ON_ERROR_STOP=1", *connection_args,
            "-d", base, "-f", str(schema_file)], env=env, capture_output=True, text=True, timeout=60)
        if restored.returncode:
            raise RuntimeError("Initializing the scale schema failed: " + sanitize(restored.stderr)[-1500:])
        for migration in before_history:
            migration_id = migration["MigrationId"].replace("'", "''")
            product_version = migration["ProductVersion"].replace("'", "''")
            query(base, 'INSERT INTO nba."__EFMigrationsHistory"("MigrationId","ProductVersion") '
                f"VALUES ('{migration_id}','{product_version}');")
        run_child(base, ["--historical-monthly-scale-setup"])
        if not fixture_file.is_file():
            raise RuntimeError("The monthly setup produced no synthetic fixture metadata.")
        seeded_digest = digest(fingerprints(base, before_inventory))
        for key, path_kind, days in CASES:
            database = base + "_" + key
            query(source_database, f"CREATE DATABASE {database} TEMPLATE {base};")
            clone_proof[key] = digest(fingerprints(database, before_inventory))
            if clone_proof[key] != seeded_digest:
                raise RuntimeError("A measurement clone differs from the common synthetic seed.")
            report_path = artifact_dir / (key + ".json")
            print(f"Monthly scale: running fresh {path_kind} {days}-day worker.", flush=True)
            run_child(database, ["--historical-monthly-scale-worker", path_kind, str(days)], report_path)
            if not report_path.is_file():
                raise RuntimeError("A monthly worker produced no measurement report.")
            value = json.loads(report_path.read_text())
            inspect_evidence(value)
            workers[key] = validate_worker(value, path_kind, days)
            if set(value["before"]["tables"]) != set(before_inventory["ml"]):
                raise RuntimeError("The scale worker storage inventory differs from the installed ML schema.")
        equality = compare_workers(workers)
    except BaseException as error:
        failure = error
    finally:
        if created:
            try:
                owned = json.loads(query(source_database, "SELECT coalesce(json_agg(datname ORDER BY datname),'[]') FROM pg_database "
                    f"WHERE datname='{base}' OR left(datname,{len(base) + 1})='{base}_';"))
                for database in sorted(owned, key=len, reverse=True):
                    if not re.fullmatch(re.escape(base) + r"(?:_[a-z0-9_]+)?", database):
                        raise RuntimeError("Refusing to clean an unexpected scale database name.")
                    query(source_database, f"DROP DATABASE {database} WITH (FORCE);")
                    removed.append(database)
                if query(source_database, "SELECT count(*) FROM pg_database "
                    f"WHERE datname='{base}' OR left(datname,{len(base) + 1})='{base}_';") != "0":
                    raise RuntimeError("An owned scale database remains after cleanup.")
            except BaseException as error:
                cleanup_failures.append(sanitize(str(error)))
        try:
            after_inventory = inventory(source_database)
            after_rows = fingerprints(source_database, before_inventory)
            after_history = json.loads(query(source_database, history_sql))
            after_views = json.loads(query(source_database, views_sql))
            preservation = {"nbaTableCount": len(before_inventory["nba"]), "mlTableCount": len(before_inventory["ml"]),
                "viewCount": len(before_views),
                "nbaFingerprintMatched": all(after_rows[name] == value for name, value in before_rows.items() if name.startswith("nba.")),
                "mlFingerprintMatched": all(after_rows[name] == value for name, value in before_rows.items() if name.startswith("ml.")),
                "migrationHistoryMatched": before_history == after_history, "schemaInventoryMatched": before_inventory == after_inventory,
                "viewDefinitionsMatched": before_views == after_views,
                "rowFingerprintDigestBefore": digest(before_rows), "rowFingerprintDigestAfter": digest(after_rows),
                "migrationHistoryDigest": digest(before_history)}
            if not all(preservation[field] for field in ("nbaFingerprintMatched", "mlFingerprintMatched", "migrationHistoryMatched",
                    "schemaInventoryMatched", "viewDefinitionsMatched")):
                raise RuntimeError("Configured application data/schema preservation checks did not match.")
        except BaseException as error:
            cleanup_failures.append(sanitize(str(error)))
        try:
            shutil.rmtree(artifact_dir)
        except BaseException as error:
            cleanup_failures.append("Temporary artifact cleanup failed: " + sanitize(str(error)))
    if failure or cleanup_failures:
        raise RuntimeError("\n".join(([sanitize(str(failure))] if failure else []) + cleanup_failures)) from None
    report = {"reportVersion": "historical-monthly-scale-report-v1", "generatedAtUtc": datetime.now(timezone.utc).isoformat(),
        "workers": workers, "equality": equality, "controlledSummary": {key: summarize_worker(value) for key, value in workers.items()},
        "controlledWeekToMonthGrowth": {"legacy": growth(workers["l7"], workers["l31"]), "shared": growth(workers["s7"], workers["s31"])},
        "commonSyntheticSeedFingerprint": seeded_digest, "cloneSeedFingerprints": clone_proof,
        "archivedWeeklyStep18": archived_weekly_summary(), "sourcePreservation": preservation,
        "cleanup": {"isolatedDatabasesRemoved": removed, "noOwnedDatabaseRemains": True, "temporaryArtifactsRemoved": True},
        "measurementScope": {"input": "same deterministic 72-game monthly fixture for every cohort", "freshWorkerProcesses": 4,
            "order": [key for key, _, _ in CASES], "trialsPerCohort": 1, "forcedCacheFlush": False,
            "memory": "Application-process only: approximate managed heap and sampled working-set peaks are lower bounds; lifetime OS peak includes the whole fresh worker, not a phase delta. PostgreSQL server memory and network/WAL bytes are not measured.",
            "sql": "EF command starts and command-text UTF8 bytes; not per-statement/trigger counts or network payload.",
            "storage": "All 22 ML tables: actual rows, row-JSON UTF8 bytes, payload JSON bytes and relation size including indexes/TOAST.",
            "fullSeasonCapacityProjection": False, "networkScraping": False, "productionGeneration": False, "modelTraining": False}}
    inspect_evidence(report)
    output = args.output.resolve()
    output.parent.mkdir(parents=True, exist_ok=True)
    pending = output.with_name("." + output.name + "." + uuid.uuid4().hex + ".tmp")
    try:
        pending.write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n")
        os.replace(pending, output)
    finally:
        pending.unlink(missing_ok=True)
    print("Monthly scale evidence saved: " + str(output), flush=True)
    print("Exact parity, source preservation and disposable database cleanup passed.", flush=True)


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        raise SystemExit(str(error)) from None

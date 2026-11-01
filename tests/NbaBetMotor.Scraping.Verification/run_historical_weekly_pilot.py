"""Run the seven-day pilot in disposable databases and publish evidence only after cleanup.

From server (build first):
    python3 tests/NbaBetMotor.Scraping.Verification/run_historical_weekly_pilot.py

The configured application database supplies schema and preservation fingerprints only.
Its connection string is never written to the evidence or passed on a command line.
"""

from __future__ import annotations

import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile
import uuid


STAGE = Path(__file__).resolve().parent
SERVER = STAGE.parents[1]
PREFIX = "nba_scrape_workflow_test_weekly_"


def connection_parts(value: str) -> list[str]:
    """Split ADO connection fields while respecting quoted semicolons/doubled quotes."""
    parts: list[str] = []
    start, index, quote = 0, 0, None
    while index < len(value):
        char = value[index]
        if quote:
            if char == quote:
                if index + 1 < len(value) and value[index + 1] == quote:
                    index += 1
                else:
                    quote = None
        elif char in ('"', "'"):
            quote = char
        elif char == ";":
            if value[start:index].strip():
                parts.append(value[start:index].strip())
            start = index + 1
        index += 1
    if quote:
        raise RuntimeError("The configured database connection has unmatched quotes.")
    if value[start:].strip():
        parts.append(value[start:].strip())
    return parts


def field_value(value: str) -> str:
    value = value.strip()
    if len(value) >= 2 and value[0] in ('"', "'") and value[-1] == value[0]:
        return value[1:-1].replace(value[0] * 2, value[0])
    return value


def digest(value: object) -> str:
    return hashlib.sha256(json.dumps(value, sort_keys=True, separators=(",", ":")).encode()).hexdigest()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=SERVER / "docs/verification/historical-weekly-pilot.json")
    parser.add_argument("--timeout-seconds", type=int, default=240)
    args = parser.parse_args()
    if not 30 <= args.timeout_seconds <= 3600:
        parser.error("--timeout-seconds must be between 30 and 3600.")
    binary = STAGE / "bin/Debug/net8.0/NbaBetMotor.Scraping.Verification.dll"
    if not binary.is_file():
        raise RuntimeError("Build NbaBetMotor.sln before running the weekly pilot.")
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
        for sensitive in (source, password, host, username):
            if sensitive:
                value = value.replace(sensitive, "[redacted]")
        return value

    def query(database: str, sql: str, timeout: int = 60) -> str:
        try:
            result = subprocess.run([psql, "-X", "-A", "-t", "-w", "-v", "ON_ERROR_STOP=1",
                                     *connection_args, "-d", database, "-c", sql],
                                    env=env, capture_output=True, text=True, timeout=timeout)
        except subprocess.TimeoutExpired:
            raise RuntimeError("PostgreSQL pilot operation timed out.") from None
        except OSError as error:
            raise RuntimeError("PostgreSQL pilot operation failed: " + sanitize(str(error))) from None
        if result.returncode:
            raise RuntimeError("PostgreSQL pilot operation failed: " + sanitize(result.stderr)[-2000:])
        return result.stdout.strip()

    def inventory() -> dict:
        value = json.loads(query(source_database, """SELECT jsonb_build_object(
          'nba', (SELECT coalesce(jsonb_agg(table_name ORDER BY table_name),'[]')
                  FROM information_schema.tables WHERE table_schema='nba' AND table_type='BASE TABLE'
                  AND table_name <> '__EFMigrationsHistory'),
          'ml', (SELECT coalesce(jsonb_agg(table_name ORDER BY table_name),'[]')
                 FROM information_schema.tables WHERE table_schema='ml' AND table_type='BASE TABLE'))::text;"""))
        if not value["nba"] or any(not re.fullmatch(r"[a-z_]+", table) for tables in value.values() for table in tables):
            raise RuntimeError("Unexpected source table inventory; no pilot database was created.")
        return value

    def fingerprints(tables: dict) -> dict:
        result = {}
        for schema, names in tables.items():
            for table in names:
                # Aggregate fixed-size row hashes, never one huge full-table JSON value.
                result[f"{schema}.{table}"] = query(source_database,
                    "SELECT count(*)::text || ':' || md5(coalesce(string_agg(row_hash,'' ORDER BY row_hash),'')) "
                    f"FROM (SELECT md5(to_jsonb(t)::text) row_hash FROM {schema}.{table} t) rows;")
        return result

    history_sql = """SELECT coalesce(jsonb_agg(to_jsonb(h) ORDER BY h."MigrationId"),'[]')::text
        FROM nba."__EFMigrationsHistory" h;"""
    views_sql = """SELECT coalesce(jsonb_agg(jsonb_build_object('schema',n.nspname,'name',c.relname,
        'definition',pg_get_viewdef(c.oid,true)) ORDER BY n.nspname,c.relname),'[]')::text
        FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
        WHERE n.nspname IN ('nba','ml') AND c.relkind IN ('v','m');"""
    before_inventory = inventory()
    before_rows = fingerprints(before_inventory)
    before_history = json.loads(query(source_database, history_sql))
    before_views = json.loads(query(source_database, views_sql))
    database = PREFIX + uuid.uuid4().hex[:16]
    # Both the base and its optional legacy/shared/resume clones belong to this invocation.
    assert re.fullmatch(PREFIX + r"[a-f0-9]{16}", database) and len(database + "_legacy") <= 63
    artifact_dir = Path(tempfile.mkdtemp(prefix="nba-weekly-pilot-"))
    removed: list[str] = []
    created = False
    pilot = None
    failure: BaseException | None = None
    cleanup_failures: list[str] = []
    preservation = {}
    try:
        ddl = subprocess.run([pg_dump, "--schema-only", "--schema=nba", "--schema=ml", "--no-owner",
                              "--no-privileges", "-w", *connection_args, "-d", source_database],
                             env=env, capture_output=True, text=True, timeout=60)
        if ddl.returncode:
            raise RuntimeError("Reading the installed schema failed: " + sanitize(ddl.stderr)[-1500:])
        schema_file = artifact_dir / "schema.sql"
        schema_file.write_text(ddl.stdout)
        query(source_database, f"CREATE DATABASE {database} TEMPLATE template0;")
        created = True
        restored = subprocess.run([psql, "-X", "-w", "-v", "ON_ERROR_STOP=1", *connection_args,
                                   "-d", database, "-f", str(schema_file)],
                                  env=env, capture_output=True, text=True, timeout=60)
        if restored.returncode:
            raise RuntimeError("Initializing the isolated schema failed: " + sanitize(restored.stderr)[-1500:])
        for migration in before_history:
            migration_id = migration["MigrationId"].replace("'", "''")
            product_version = migration["ProductVersion"].replace("'", "''")
            query(database, 'INSERT INTO nba."__EFMigrationsHistory"("MigrationId","ProductVersion") '
                  f"VALUES ('{migration_id}','{product_version}');")
        child_env = os.environ.copy()
        filtered = [part for part in parts if part.split("=", 1)[0].strip().lower() not in ("database", "initial catalog")]
        child_env["NBA_SCRAPE_TEST_CONNECTION_STRING"] = ";".join(filtered) + ";Database=" + database
        raw_report = artifact_dir / "pilot.json"
        child_env["NBA_WEEKLY_PILOT_REPORT"] = str(raw_report)
        child = subprocess.run([dotnet, str(binary), "--historical-weekly-pilot-only"],
                               cwd=SERVER, env=child_env, capture_output=True, text=True, timeout=args.timeout_seconds)
        if child.returncode:
            raise RuntimeError("Weekly pilot verification failed (exit " + str(child.returncode) + ").\n"
                               + sanitize(child.stderr)[-10000:])
        if not raw_report.is_file():
            raise RuntimeError("The weekly pilot produced no measurement report.")
        raw = raw_report.read_text()
        if source in raw or password and password in raw:
            raise RuntimeError("The measurement report unexpectedly contains connection information.")
        pilot = json.loads(raw)
        if not isinstance(pilot, dict):
            raise RuntimeError("The weekly pilot measurement report must be a JSON object.")
        def inspect_evidence(value: object) -> None:
            if isinstance(value, dict):
                for name, nested in value.items():
                    if name.lower().replace("_", "") in ("connectionstring", "password", "pwd", "host", "hostname", "username", "userid"):
                        raise RuntimeError("The measurement report unexpectedly contains connection fields.")
                    inspect_evidence(nested)
            elif isinstance(value, list):
                for nested in value:
                    inspect_evidence(nested)
            elif isinstance(value, str) and any(secret and secret in value for secret in (source, password)):
                raise RuntimeError("The measurement report unexpectedly contains connection information.")
        inspect_evidence(pilot)
        for line in child.stdout.splitlines():
            if "verification passed" in line.lower():
                print(sanitize(line))
    except BaseException as error:
        failure = error
    finally:
        if created:
            try:
                owned = json.loads(query(source_database,
                    "SELECT coalesce(json_agg(datname ORDER BY datname),'[]') FROM pg_database "
                    f"WHERE datname = '{database}' OR left(datname,{len(database) + 1}) = '{database}_';"))
                # Drop clones first; never derive a DROP target from an unconstrained connection string.
                for name in sorted(owned, key=len, reverse=True):
                    if not re.fullmatch(re.escape(database) + r"(?:_[a-z0-9_]+)?", name):
                        raise RuntimeError("Refusing to clean an unexpected pilot database name.")
                    query(source_database, f"DROP DATABASE {name} WITH (FORCE);")
                    removed.append(name)
                remaining = query(source_database, "SELECT count(*) FROM pg_database "
                    f"WHERE datname = '{database}' OR left(datname,{len(database) + 1}) = '{database}_';")
                if remaining != "0":
                    raise RuntimeError("An owned disposable pilot database remains.")
            except BaseException as error:
                cleanup_failures.append(sanitize(str(error)))
        try:
            after_inventory = inventory()
            after_rows = fingerprints(before_inventory)
            after_history = json.loads(query(source_database, history_sql))
            after_views = json.loads(query(source_database, views_sql))
            same_nba = all(after_rows[name] == value for name, value in before_rows.items() if name.startswith("nba."))
            same_ml = all(after_rows[name] == value for name, value in before_rows.items() if name.startswith("ml."))
            preservation = {
                "nbaTableCount": len(before_inventory["nba"]), "mlTableCount": len(before_inventory["ml"]),
                "viewCount": len(before_views), "nbaFingerprintMatched": same_nba, "mlFingerprintMatched": same_ml,
                "migrationHistoryMatched": after_history == before_history,
                "schemaInventoryMatched": after_inventory == before_inventory,
                "viewDefinitionsMatched": after_views == before_views,
                "rowFingerprintDigestBefore": digest(before_rows), "rowFingerprintDigestAfter": digest(after_rows),
                "migrationHistoryDigest": digest(before_history),
            }
            if not all(preservation[field] for field in ("nbaFingerprintMatched", "mlFingerprintMatched",
                    "migrationHistoryMatched", "schemaInventoryMatched", "viewDefinitionsMatched")):
                raise RuntimeError("Configured application data/schema preservation checks did not match.")
        except BaseException as error:
            cleanup_failures.append(sanitize(str(error)))
        try:
            shutil.rmtree(artifact_dir)
        except BaseException as error:
            cleanup_failures.append("Temporary artifact cleanup failed: " + sanitize(str(error)))
    if failure or cleanup_failures:
        diagnostics = ([sanitize(str(failure))] if failure else []) + cleanup_failures
        raise RuntimeError("\n".join(diagnostics)) from None
    report = {
        "reportVersion": "historical-weekly-pilot-report-v1",
        "generatedAtUtc": datetime.now(timezone.utc).isoformat(), "pilot": pilot,
        "sourcePreservation": preservation,
        "cleanup": {"isolatedDatabasesRemoved": removed, "noOwnedDatabaseRemains": True, "temporaryArtifactsRemoved": True},
        "measurementScope": {"input": "deterministic synthetic fixture", "sourceDatabase": "schema and read-only fingerprints only",
            "networkScraping": False, "productionGeneration": False, "modelTraining": False},
    }
    output = args.output.resolve()
    output.parent.mkdir(parents=True, exist_ok=True)
    pending = output.with_name("." + output.name + "." + uuid.uuid4().hex + ".tmp")
    try:
        pending.write_text(json.dumps(report, indent=2, ensure_ascii=False) + "\n")
        os.replace(pending, output)
    finally:
        pending.unlink(missing_ok=True)
    print("Weekly pilot evidence saved: " + str(output))
    print("Configured application rows, migrations and views preserved; owned disposable databases removed.")


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        # Every operation that can carry connection diagnostics sanitizes before reaching this boundary.
        raise SystemExit(str(error)) from None

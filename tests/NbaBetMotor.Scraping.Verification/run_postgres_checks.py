from pathlib import Path
import json
import os
import re
import subprocess
import uuid
import socket
import time
import urllib.request
import urllib.error

stage = Path(__file__).resolve().parent
import tempfile
artifact_dir = Path(tempfile.mkdtemp(prefix='nba-workflow-check-'))
api = stage.parents[1] / 'src/NbaBetMotor.Api'
source = json.loads((api / 'appsettings.json').read_text())['ConnectionStrings']['NbaBetMotor']
fields = {key.strip().lower(): value.strip() for part in source.split(';') if part.strip()
          for key, value in [part.split('=', 1)]}
env = os.environ.copy()
env['PGPASSWORD'] = fields.get('password', '')
env['PGCONNECT_TIMEOUT'] = '5'
import shutil
psql = shutil.which('psql')
pg_dump = shutil.which('pg_dump')
if not psql or not pg_dump:
    raise RuntimeError('PostgreSQL psql and pg_dump must be available on PATH.')
connection_args = ['-h', fields['host'], '-p', fields.get('port', '5432'), '-U', fields['username']]
test_database = 'nba_scrape_workflow_test_' + uuid.uuid4().hex[:16]


def query(database, sql):
    completed = subprocess.run([psql, '-X', '-A', '-t', '-w', '-v', 'ON_ERROR_STOP=1',
                                *connection_args, '-d', database, '-c', sql],
                               env=env, capture_output=True, text=True, timeout=25)
    if completed.returncode:
        diagnostics = completed.stderr.replace(source, '[redacted connection]')
        if fields.get('password'):
            diagnostics = diagnostics.replace(fields['password'], '[redacted password]')
        raise RuntimeError('PostgreSQL test setup/cleanup failed (exit ' + str(completed.returncode) + '). ' + diagnostics[-1500:])
    return completed.stdout.strip()


tables = json.loads(query(fields['database'], "SELECT json_agg(table_name ORDER BY table_name) FROM information_schema.tables WHERE table_schema='nba' AND table_type='BASE TABLE' AND table_name <> '__EFMigrationsHistory';"))
assert len(tables) >= 17 and all(re.fullmatch('[a-z_]+', name) for name in tables)


def fingerprint():
    # Hash each complete row before aggregation: full-table JSON can exceed PostgreSQL's
    # single-value limit once several seasons of player/period facts have been imported.
    return {table: query(fields['database'], "SELECT count(*)::text || ':' || md5(coalesce(string_agg(row_hash,'' ORDER BY row_hash),'')) FROM (SELECT md5(to_jsonb(t)::text) row_hash FROM nba." + table + " t) rows;")
            for table in tables}


before = fingerprint()
migration_history_before = query(fields['database'], """SELECT coalesce(jsonb_agg(to_jsonb(h) ORDER BY h."MigrationId")::text,'[]') FROM nba."__EFMigrationsHistory" h;""")
dump = subprocess.run([pg_dump, '--schema-only', '--schema=nba', '--schema=ml', '--no-owner',
                       '--no-privileges', '-w', *connection_args, '-d', fields['database']],
                      env=env, capture_output=True, text=True, timeout=25)
if dump.returncode:
    raise RuntimeError('Reading the installed NBA schema failed.')
ddl = artifact_dir / 'isolated-nba-schema.sql'
ddl.write_text(dump.stdout)
created = False
try:
    query(fields['database'], 'CREATE DATABASE ' + test_database + ' TEMPLATE template0;')
    created = True
    initialized = subprocess.run([psql, '-X', '-w', '-v', 'ON_ERROR_STOP=1',
                                  *connection_args, '-d', test_database, '-f', str(ddl)],
                                 env=env, capture_output=True, text=True, timeout=25)
    if initialized.returncode:
        raise RuntimeError('Initializing the isolated NBA schema failed.')
    # Copy only migration metadata, so a current schema is not mistaken for the old baseline.
    for history in json.loads(migration_history_before):
        migration_id = history['MigrationId'].replace("'", "''")
        product_version = history['ProductVersion'].replace("'", "''")
        query(test_database, "INSERT INTO nba.\"__EFMigrationsHistory\"(\"MigrationId\",\"ProductVersion\") VALUES ('" + migration_id + "','" + product_version + "');")
    test_parts = [part for part in source.split(';') if part.strip()
                  and part.split('=', 1)[0].strip().lower() not in ['database', 'initial catalog']]
    test_env = os.environ.copy()
    test_env['NBA_SCRAPE_TEST_CONNECTION_STRING'] = ';'.join(test_parts) + ';Database=' + test_database
    result = subprocess.run(['dotnet', str(stage / 'bin/Debug/net8.0/NbaBetMotor.Scraping.Verification.dll')],
                            env=test_env, capture_output=True, text=True, timeout=120)
    if result.returncode:
        diagnostics = result.stderr.replace(source, '[redacted connection]')
        if fields.get('password'):
            diagnostics = diagnostics.replace(fields['password'], '[redacted password]')
        diagnostic_excerpt = diagnostics if len(diagnostics) <= 10000 else diagnostics[:4000] + '\n[... middle of diagnostic omitted ...]\n' + diagnostics[-6000:]
        raise RuntimeError('Workflow verification failed; exit ' + str(result.returncode) + '.\n' + diagnostic_excerpt)
    print('\n'.join(line for line in result.stdout.splitlines() if 'verification passed' in line.lower()))
    # Boot the actual API entry point as well: Swagger/controller wiring and health
    # must work with the configured DI, not only the verification host.
    with socket.socket() as port_probe:
        port_probe.bind(('127.0.0.1', 0))
        api_port = port_probe.getsockname()[1]
    api_env = os.environ.copy()
    api_env['ASPNETCORE_ENVIRONMENT'] = 'Development'
    api_env['ASPNETCORE_URLS'] = 'http://127.0.0.1:' + str(api_port)
    api_env['ConnectionStrings__NbaBetMotor'] = test_env['NBA_SCRAPE_TEST_CONNECTION_STRING']
    api_env['Scraping__RawHtmlDirectory'] = str(artifact_dir / 'raw-html')
    api_process = None
    try:
        with tempfile.TemporaryFile() as private_log:
            api_process = subprocess.Popen(['dotnet', str(api / 'bin/Debug/net8.0/NbaBetMotor.Api.dll')],
                                           cwd=api, env=api_env, stdout=private_log, stderr=subprocess.STDOUT)
            deadline = time.monotonic() + 20
            base_url = 'http://127.0.0.1:' + str(api_port)
            while True:
                if api_process.poll() is not None:
                    raise RuntimeError('The actual API exited during its startup verification.')
                try:
                    with urllib.request.urlopen(base_url + '/health/database', timeout=2) as response:
                        assert response.status == 200 and response.read() == b'Healthy'
                    break
                except urllib.error.URLError:
                    if time.monotonic() > deadline:
                        raise RuntimeError('The actual API health verification timed out.') from None
                    time.sleep(0.1)
            with urllib.request.urlopen(base_url + '/swagger/v1/swagger.json', timeout=3) as response:
                swagger = json.load(response)
            expected_paths = {'/api/scraping/runs', '/api/scraping/runs/{runId}',
                              '/api/scraping/runs/{runId}/cancel', '/api/games', '/api/games/{gameId}', '/api/data-reviews', '/api/data-reviews/{id}',
                              '/api/data-reviews/{id}/draft', '/api/data-reviews/{id}/approve', '/api/data-reviews/{id}/reopen',
                              '/api/box-scores', '/api/box-scores/filter-options', '/api/data-reviews/filter-options',
                              '/api/depth-charts', '/api/depth-charts/teams/{teamSeasonId}/layout',
                              '/api/depth-charts/teams/{teamSeasonId}/layout/reset',
                              '/api/source-imports', '/api/source-imports/{id}', '/api/source-imports/{id}/resolve',
                              '/api/games/{gameId}/sources', '/api/depth-charts/runs/{runId}/identities',
                              '/api/depth-charts/runs/{runId}/teams/{teamSeasonId}/identities',
                              '/api/teams', '/api/teams/{franchiseId}/seasons/{seasonEndYear}',
                              '/api/players', '/api/players/{playerId}/seasons/{seasonEndYear}'}
            assert expected_paths <= set(swagger['paths']), 'Scraping/game routes were missing from Swagger.'
            for path in ['/api/box-scores', '/api/data-reviews', '/api/depth-charts']:
                with urllib.request.urlopen(base_url + path + '?page=1&pageSize=25', timeout=5) as response:
                    listing = json.load(response)
                    assert listing['page'] == 1 and listing['pageSize'] == 25
                    assert isinstance(listing['items'], list) and listing['total'] >= len(listing['items'])
                for invalid in ['page=0', 'pageSize=101']:
                    try:
                        urllib.request.urlopen(base_url + path + '?' + invalid, timeout=5)
                    except urllib.error.HTTPError as error:
                        assert error.code == 400, path + ' should reject invalid pagination.'
                    else:
                        raise AssertionError(path + ' accepted invalid pagination.')
            for path in ['/api/box-scores/filter-options', '/api/data-reviews/filter-options']:
                with urllib.request.urlopen(base_url + path, timeout=5) as response:
                    options = json.load(response)
                    assert isinstance(options['seasons'], list) and isinstance(options['teams'], list)
            with urllib.request.urlopen(base_url + '/api/teams', timeout=5) as response:
                teams = json.load(response)
                assert isinstance(teams['items'], list) and teams['defaultSeasonEndYear'] >= 1947
                assert len({team['franchiseId'] for team in teams['items']}) == len(teams['items'])
            if teams['items']:
                team = teams['items'][0]
                with urllib.request.urlopen(base_url + '/api/teams/' + str(team['franchiseId']) + '/seasons/' + str(teams['defaultSeasonEndYear']), timeout=5) as response:
                    view = json.load(response)
                    assert view['selectedSeasonEndYear'] == teams['defaultSeasonEndYear']
                    assert view['team']['teamSeasonId'] == team['teamSeasonId']
                    assert view['games']['page'] == 1 and view['games']['pageSize'] == 5
                    assert len(view['games']['items']) <= 5
                    if view['depthChart']:
                        assert view['depthChart']['team']['teamSeasonId'] == team['teamSeasonId']
            with urllib.request.urlopen(base_url + '/api/players', timeout=10) as response:
                players = json.load(response)
                assert isinstance(players['items'], list) and players['defaultSeasonEndYear'] >= 1947
                assert players['page'] == 1 and players['pageSize'] == 25
                assert len({player['playerId'] for player in players['items']}) == len(players['items'])
            if players['items']:
                player = players['items'][0]
                with urllib.request.urlopen(base_url + '/api/players/' + str(player['playerId']) + '/seasons/' + str(players['selectedSeasonEndYear']), timeout=10) as response:
                    profile = json.load(response)
                    assert profile['player']['playerId'] == player['playerId']
                    assert profile['selectedSeasonEndYear'] == players['selectedSeasonEndYear']
                    assert profile['gameLog']['page'] == 1 and profile['gameLog']['pageSize'] == 10
                    assert len(profile['gameLog']['items']) <= 10
                    assert profile['last5']['gamesPlayed'] <= 5 and profile['last10']['gamesPlayed'] <= 10
            print('Actual API entry point verification passed: startup, database health and all UI routes in Swagger.')
    finally:
        if api_process is not None and api_process.poll() is None:
            api_process.terminate()
            try:
                api_process.wait(timeout=8)
            except subprocess.TimeoutExpired:
                api_process.kill()
                api_process.wait(timeout=5)
finally:
    if created:
        query(fields['database'], 'DROP DATABASE ' + test_database + ' WITH (FORCE);')
        print('Isolated workflow database removed.')
    assert fingerprint() == before, 'Existing NBA records changed during verification.'
    assert query(fields['database'], """SELECT coalesce(jsonb_agg(to_jsonb(h) ORDER BY h."MigrationId")::text,'[]') FROM nba."__EFMigrationsHistory" h;""") == migration_history_before, 'Existing EF migration history changed during verification.'
    print(f'Existing rows in all {len(tables)} nba_bet_motor tables and EF migration history are unchanged.')
    shutil.rmtree(artifact_dir)

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;
using Npgsql;

/// <summary>Measured seven-cutoff integration pilot, restricted to a disposable synthetic database family.</summary>
internal static partial class HistoricalWeeklyPilotVerification
{
    private static int _checks;
    private static readonly JsonSerializerOptions ReportOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private static readonly string[] Tables = ["card_input_snapshots", "card_input_rows", "player_season_daily_states",
        "card_generation_runs", "card_run_items", "card_publications", "card_publication_items", "card_publication_heads",
        "historical_card_sources", "historical_card_source_games", "historical_player_datasets", "historical_dataset_days",
        "historical_player_days", "historical_player_windows", "historical_player_window_halves", "historical_dataset_jobs",
        "card_calculation_profiles", "player_season_cards", "player_profile_curve_points", "daily_card_jobs", "daily_card_job_days", "annual_card_jobs", "historical_cleanup_receipts", "historical_cleanup_jobs"];

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        var baseName = settings.Database ?? "";
        if (!baseName.StartsWith("nba_scrape_workflow_test_weekly_", StringComparison.Ordinal)
            || baseName.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '_')) || baseName.Length > 54)
            throw new InvalidOperationException("The weekly pilot requires its runner-owned disposable database.");
        _checks = 0;
        var setup = Stopwatch.StartNew();
        HistoricalWeeklyPilotFixture.Fixture fixture;
        await using (var provider = Provider(connectionString, new WeeklyPilotMeasurements()))
        {
            await Call(provider, async services => { await services.GetRequiredService<NbaDbContext>().Database.MigrateAsync(); return true; });
            fixture = await HistoricalWeeklyPilotFixture.SeedAsync(connectionString, provider);
        }
        NpgsqlConnection.ClearAllPools();
        var adminSettings = new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" };
        await using var admin = new NpgsqlConnection(adminSettings.ConnectionString); await admin.OpenAsync();
        var created = new List<string>();
        string? reportJson = null;
        try
        {
            foreach (var suffix in new[] { "legacy", "shared", "resume" })
            {
                var name = baseName + "_" + suffix;
                await using var command = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE {baseName}", admin);
                await command.ExecuteNonQueryAsync(); created.Add(name);
            }
            setup.Stop();
            string Connection(string suffix) => new NpgsqlConnectionStringBuilder(connectionString) { Database = baseName + "_" + suffix }.ConnectionString;
            var cloneProof = new Dictionary<string, string>();
            foreach (var suffix in new[] { "legacy", "shared", "resume" }) cloneProof[suffix] = await CanonicalFingerprint(Connection(suffix));
            Check(cloneProof.Values.Distinct().Count() == 1, "Synthetic NBA and annual rows differ between path clones.");

            var legacy = await Legacy(Connection("legacy"), fixture);
            var shared = await Shared(Connection("shared"), fixture, legacy);
            var resumed = await Resumed(Connection("resume"), fixture, legacy, shared);
            var report = new
            {
                reportVersion = "historical-weekly-pilot-v1", generatedAtUtc = DateTimeOffset.UtcNow,
                environment = new { runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                    os = System.Runtime.InteropServices.RuntimeInformation.OSDescription, processorCount = Environment.ProcessorCount,
                    postgres = await Scalar(connectionString, "SHOW server_version") },
                scope = new { fixture.SeasonEndYear, fixture.FromDate, fixture.ToDate, matchDayCount = fixture.Cutoffs.Length,
                    annualPlayerCount = fixture.AnnualPlayerIds.Length,
                    canonicalPlayerCount = int.Parse(await Scalar(connectionString, "SELECT count(*) FROM nba.players"), CultureInfo.InvariantCulture), frozenCatalogGames = fixture.Games.Count,
                    frozenExcludedGames = fixture.Games.Count(g => g.IsExcluded), playerDays = shared.Rows.Count,
                    playerDaysPerCutoff = shared.Rows.GroupBy(r => r.AsOfDateExclusive).Select(g => new { date = g.Key, players = g.Count() }),
                    windowsPerPlayerDay = 4, halvesPerPlayerDay = 8, synthetic = true },
                equality = new { passed = true, checks = _checks, rawPrefixDigests = legacy.RawPrefixDigests,
                    modelSemanticDigest = Digest(Semantics(shared.Rows)), cloneCanonicalAndAnnualFingerprint = cloneProof,
                    compared = "All model numeric/support/date/role/shooting fields; references/status/coverage/recency/team stints/issues; recent membership; derived legacy differences; exact decimal/null semantics.",
                    normalized = "Physical state/dataset/job/publication IDs and calculation timestamps; unbounded season game-ID lists are deliberately absent in model output. Daily input/result hash encodings differ by storage family and are not equated; shared clean/resume input/result hashes are equated." },
                setup = new { elapsedMilliseconds = setup.Elapsed.TotalMilliseconds, clonedDatabases = 3, excludedFromPathMeasurements = true },
                legacy = legacy.Report, shared = shared.Report, resume = resumed,
                measurementContract = new { trials = 1, order = "legacy then shared then recovery; common seeded template; no forced OS/PostgreSQL cache flush",
                    timing = "Stopwatch wall time; setup/cloning and equality comparison excluded from measured production phases; capture, generation/publication and full-result reads separate",
                    sql = "EF command starts, including monitor and failed attempts; batched statements count as one; direct Npgsql audit/storage queries excluded; commandTextUtf8Bytes is SQL text only, not network bytes",
                    storage = "Observed row counts, UTF8 JSON text bytes and pg_total_relation_size including indexes/TOAST; physical deltas depend on page allocation",
                    limits = "Synthetic seven-day integration pilot, not an NBA-sized capacity benchmark; no full-season extrapolation, prediction metric or production rollout" }
            };
            reportJson = JsonSerializer.Serialize(report, ReportOptions);
            Console.WriteLine($"Historical weekly pilot verification passed: {_checks} isolated checks, 7 cutoffs, {shared.Rows.Count} exact player-days, legacy/shared parity, replay, recovery and measured SQL/storage.");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            foreach (var name in created.AsEnumerable().Reverse())
            {
                await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
            }
        }
        if (reportJson is not null && Environment.GetEnvironmentVariable("NBA_WEEKLY_PILOT_REPORT") is { Length: > 0 } path)
        {
            var report = System.Text.Json.Nodes.JsonNode.Parse(reportJson)!.AsObject();
            report["cloneCleanup"] = JsonSerializer.SerializeToNode(new { ownedDatabases = created, removed = true, count = created.Count }, ReportOptions);
            await File.WriteAllTextAsync(path, report.ToJsonString(ReportOptions) + Environment.NewLine);
        }
    }

    private sealed record LegacyResult(Dictionary<(DateOnly Day, long Player), StoredDailyState> Values,
        Dictionary<string, string> RawPrefixDigests, object Report);
    private sealed record SharedResult(IReadOnlyList<HistoricalModelPlayerDay> Rows, HistoricalCalculationInput Input,
        HistoricalDatasetJobInfo Job, object Report);

    private static async Task<LegacyResult> Legacy(string connection, HistoricalWeeklyPilotFixture.Fixture fixture)
    {
        var meter = new WeeklyPilotMeasurements(); await using var provider = Provider(connection, meter, fixture);
        var before = await Storage(connection); var phases = new List<object>();
        var snapshots = new List<StoredCardSnapshot>();
        var captures = await meter.MeasureAsync("seven_daily_prefix_captures", async () =>
        {
            foreach (var day in fixture.Cutoffs) snapshots.Add(await Call(provider, s => s.GetRequiredService<ICardPersistenceStore>().CaptureAsync(fixture.DailyRequest(day))));
        }); phases.Add(captures);
        var generated = new List<DailyStateGenerationResult>();
        phases.Add(await meter.MeasureAsync("seven_legacy_daily_generations_and_publications", async () =>
        {
            foreach (var snapshot in snapshots)
            {
                var result = await Call(provider, s => s.GetRequiredService<IDailyStateGenerationService>().GenerateAsync(
                    new(snapshot.SnapshotId, "weekly-legacy-" + snapshot.Capture.AsOfDateExclusive, fixture.PublicationId)));
                Check(result.Run.Status == "succeeded" && result.PublicationStatus == "published" && result.PublicationId.HasValue,
                    "The actual legacy generation/publication did not complete its full cutoff."); generated.Add(result);
            }
        }));
        var values = new Dictionary<(DateOnly Day, long Player), StoredDailyState>();
        phases.Add(await meter.MeasureAsync("legacy_full_result_reads", async () =>
        {
            foreach (var result in generated)
            foreach (var item in result.Run.Items)
            {
                var state = await Call(provider, s => s.GetRequiredService<ICardPersistenceStore>().GetDailyAsync(item.DailyStateId!.Value));
                values.Add((result.AsOfDateExclusive, item.PlayerId), state);
            }
        }));
        var after = await Storage(connection); var fingerprint = await MlFingerprint(connection);
        phases.Add(await meter.MeasureAsync("legacy_identical_replay", async () =>
        {
            foreach (var snapshot in snapshots)
            {
                var replayed = await Call(provider, s => s.GetRequiredService<ICardPersistenceStore>().CaptureAsync(fixture.DailyRequest(snapshot.Capture.AsOfDateExclusive!.Value)));
                var result = await Call(provider, s => s.GetRequiredService<IDailyStateGenerationService>().GenerateAsync(
                    new(replayed.SnapshotId, "weekly-legacy-" + snapshot.Capture.AsOfDateExclusive, fixture.PublicationId)));
                Check(replayed.SnapshotId == snapshot.SnapshotId && result.CalculatedPlayers == 0 && result.ReusedPlayers == result.Run.Items.Count,
                    "Legacy replay duplicated its raw snapshot or recalculated a completed player.");
            }
        }));
        Check(await MlFingerprint(connection) == fingerprint, "Legacy replay changed any persisted ML row.");
        var digests = snapshots.ToDictionary(s => s.Capture.AsOfDateExclusive!.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), s => Digest(RawPrefix(s.Capture)));
        return new(values, digests, new { phases, before, after, delta = Delta(before, after), replayMlFingerprintUnchanged = true });
    }

    private static async Task<SharedResult> Shared(string connection, HistoricalWeeklyPilotFixture.Fixture fixture, LegacyResult legacy)
    {
        var meter = new WeeklyPilotMeasurements(); await using var provider = Provider(connection, meter, fixture);
        var before = await Storage(connection); var phases = new List<object>();
        var captured = await meter.MeasureAsync("one_shared_season_capture", () => Call(provider,
            s => s.GetRequiredService<IHistoricalCardSourceService>().CaptureAsync(fixture.SeasonEndYear)));
        phases.Add(WithoutValue(captured));
        HistoricalDatasetJobInfo? job = null;
        phases.Add(await meter.MeasureAsync("queue_calculate_and_atomic_publish", async () =>
        {
            job = await Enqueue(provider, fixture, captured.Value.Source.SourceId, "weekly-shared-clean");
            Check(await Process(provider) == job.JobId, "The clean processor claimed another job.");
            Check((await Job(provider, job.JobId)).Status == "prepared", "The clean weekly calculation did not prepare all days.");
            await Publish(provider, job.JobId); job = await Job(provider, job.JobId);
            Check(job.Status == "succeeded", "The clean weekly publication did not succeed.");
        }));
        IReadOnlyList<HistoricalModelPlayerDay>? rows = null;
        phases.Add(await meter.MeasureAsync("shared_full_result_bounded_reads", async () => { rows = await ModelRows(provider, fixture, job!.Dataset.DatasetId); }));
        var input = await Call(provider, s => s.GetRequiredService<IHistoricalCalculationInputReader>().LoadAsync(captured.Value.Source.SourceId, fixture.PublicationId));
        var frozen = await Call(provider, s => s.GetRequiredService<ICardPersistenceStore>().LoadSnapshotAsync(input.Source.SnapshotId));
        VerifyRawPrefixes(input, frozen.Capture, fixture, legacy); VerifyValues(rows!, input, fixture, legacy);
        var after = await Storage(connection); var fingerprint = await MlFingerprint(connection);
        phases.Add(await meter.MeasureAsync("shared_identical_replay", async () =>
        {
            var capture = await Call(provider, s => s.GetRequiredService<IHistoricalCardSourceService>().CaptureAsync(fixture.SeasonEndYear));
            var replay = await Enqueue(provider, fixture, capture.Source.SourceId, "weekly-shared-clean");
            Check(capture.Reused && capture.Source.SourceId == captured.Value.Source.SourceId && replay.JobId == job!.JobId,
                "Shared replay duplicated its source or durable job.");
            Check(await Process(provider) is null, "Shared replay processed an already published job.");
            await Publish(provider, job!.JobId);
        }));
        Check(await MlFingerprint(connection) == fingerprint, "Shared replay changed any persisted ML row.");
        Check(rows!.Count == 179, "The weekly frozen player universe was not 25/25/25/26/26/26/26.");
        return new(rows!, input, job!, new { phases, before, after, delta = Delta(before, after), replayMlFingerprintUnchanged = true,
            sourceId = input.Source.SourceId, sourceHash = input.Source.SourceHash, datasetId = job!.Dataset.DatasetId, jobId = job.JobId });
    }

    private static async Task<object> Resumed(string connection, HistoricalWeeklyPilotFixture.Fixture fixture,
        LegacyResult legacy, SharedResult baseline)
    {
        var meter = new WeeklyPilotMeasurements(); var control = new Control(); var phases = new List<object>();
        await using var oldProvider = Provider(connection, meter, fixture, control);
        var captured = await Call(oldProvider, s => s.GetRequiredService<IHistoricalCardSourceService>().CaptureAsync(fixture.SeasonEndYear));
        var parent = await Enqueue(oldProvider, fixture, captured.Source.SourceId, "weekly-resume-parent");
        Check(captured.Source.SourceId == baseline.Input.Source.SourceId && captured.Source.SourceHash == baseline.Input.Source.SourceHash
            && parent.Dataset.ProfileId == baseline.Job.Dataset.ProfileId && parent.Dataset.ReferencePublicationId == baseline.Job.Dataset.ReferencePublicationId,
            "Clean and interrupted paths did not pin identical source/reference/profile identities.");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        control.AfterWrite = async (_, day, _) => { if (day.AsOfDateExclusive == fixture.Cutoffs[2]) { entered.TrySetResult(); await release.Task; } };
        meter.Reset(); var interruptedTimer = Stopwatch.StartNew(); var oldProcess = Process(oldProvider);
        try
        {
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(45)); interruptedTimer.Stop();
        phases.Add(new WeeklyPilotPhase("first_three_committed_days_before_simulated_host_loss", interruptedTimer.Elapsed.TotalMilliseconds, meter.Snapshot()));
        var prefix = await PrefixFingerprint(connection, parent.Dataset.DatasetId, fixture.Cutoffs[2]);
        var beforeRecovery = await Job(oldProvider, parent.JobId);
        Check(beforeRecovery.Status == "running" && beforeRecovery.LastCompletedDate == fixture.Cutoffs[2]
            && beforeRecovery.Dataset.Days.Count(d => d.Status == "ready") == 3, "The interruption did not occur after exactly three committed days.");
        // Canonical changes are confined to this disposable clone. Retry must keep its already sealed raw source.
        await Execute(connection, $"UPDATE nba.data_review_cases SET status='approved',approved_at=now() WHERE review_id={fixture.ReviewIds[0]};");
        control.AfterWrite = null; control.ClearWrites();
        var restartedMeter = new WeeklyPilotMeasurements();
        await using var restarted = Provider(connection, restartedMeter, fixture, control);
        HistoricalDatasetJobInfo? child = null;
        phases.Add(await restartedMeter.MeasureAsync("new_provider_recovery_frozen_retry_and_publish", async () =>
        {
            await Call(restarted, async s => { await s.GetRequiredService<IHistoricalDatasetJobProcessor>().RecoverAsync(CancellationToken.None); return true; });
            Check((await Job(restarted, parent.JobId)).Status == "interrupted", "A new provider did not revoke the stale running parent.");
            child = await Call(restarted, s => s.GetRequiredService<IHistoricalDatasetQueue>().RetryAsync(parent.JobId, new("weekly-resume-child")));
            Check(child.ParentJobId == parent.JobId && child.Dataset.DatasetId == parent.Dataset.DatasetId
                && child.Dataset.SourceId == parent.Dataset.SourceId && child.Dataset.ReferencePublicationId == parent.Dataset.ReferencePublicationId
                && child.Dataset.ProfileId == parent.Dataset.ProfileId, "Recovery retry changed its immutable dependencies.");
            Check(await Process(restarted) == child.JobId, "Recovery did not process the retry child.");
            await Publish(restarted, child.JobId); child = await Job(restarted, child.JobId);
        }));
        Check(await PrefixFingerprint(connection, parent.Dataset.DatasetId, fixture.Cutoffs[2]) == prefix,
            "Recovery rewrote committed prefix IDs, values, hashes or timestamps.");
        Check(control.Writes().SequenceEqual(fixture.Cutoffs.Skip(3)), "Retry recalculated a ready prefix or skipped a remaining day.");
        var rows = await ModelRows(restarted, fixture, child!.Dataset.DatasetId);
        var input = await Call(restarted, s => s.GetRequiredService<IHistoricalCalculationInputReader>().LoadAsync(captured.Source.SourceId, fixture.PublicationId));
        var frozen = await Call(restarted, s => s.GetRequiredService<ICardPersistenceStore>().LoadSnapshotAsync(input.Source.SnapshotId));
        VerifyRawPrefixes(input, frozen.Capture, fixture, legacy); VerifyValues(rows, input, fixture, legacy);
        Check(Canonical(Semantics(rows)) == Canonical(Semantics(baseline.Rows)), "Recovered model values differ from uninterrupted shared output.");
        Check(rows.Select(r => (r.AsOfDateExclusive, r.PlayerId, r.InputHash, r.ResultHash))
            .SequenceEqual(baseline.Rows.Select(r => (r.AsOfDateExclusive, r.PlayerId, r.InputHash, r.ResultHash))),
            "Recovered input/result hashes differ from the same frozen clean path.");
        var final = await MlFingerprint(connection);
        meter.Reset(); var late = Stopwatch.StartNew(); release.TrySetResult(); await oldProcess.WaitAsync(TimeSpan.FromSeconds(15)); late.Stop();
        phases.Add(new WeeklyPilotPhase("late_revoked_producer_completion", late.Elapsed.TotalMilliseconds, meter.Snapshot()));
        Check(await MlFingerprint(connection) == final && (await Job(restarted, parent.JobId)).Status == "interrupted"
            && (await Job(restarted, child.JobId)).Status == "succeeded", "The late revoked producer changed committed data or terminal parent/child state.");
        return new { phases, parentJobId = parent.JobId, childJobId = child.JobId, committedPrefixDays = 3,
            recalculatedRemainingDays = control.Writes().Count, prefixFingerprintUnchanged = true,
            frozenCanonicalReviewChangeIgnored = true, exactCleanSemanticAndResultHashParity = true,
            finalStorage = await Storage(connection) };
        }
        finally
        {
            release.TrySetResult();
            await oldProcess.WaitAsync(TimeSpan.FromSeconds(15));
        }
    }

    private sealed class Control
    {
        public Func<long, HistoricalCalculatedDay, CancellationToken, Task>? AfterWrite;
        private readonly List<DateOnly> _writes = [];
        public void Add(DateOnly day) { lock (_writes) _writes.Add(day); }
        public void ClearWrites() { lock (_writes) _writes.Clear(); }
        public IReadOnlyList<DateOnly> Writes() { lock (_writes) return _writes.ToArray(); }
    }
    private sealed class ControlledStore(HistoricalPlayerDatasetStore inner, Control control) : IHistoricalPlayerDatasetStore
    {
        public Task<HistoricalDatasetPrepareResult> PrepareAsync(long source, long reference, DateOnly from, DateOnly to, CancellationToken t = default) => inner.PrepareAsync(source, reference, from, to, t);
        public Task<HistoricalDatasetPrepareResult> PrepareInCurrentTransactionAsync(long source, long reference, DateOnly from, DateOnly to, CancellationToken t = default) => inner.PrepareInCurrentTransactionAsync(source, reference, from, to, t);
        public Task<HistoricalDatasetInfo> GetAsync(long id, CancellationToken t = default) => inner.GetAsync(id, t);
        public Task<HistoricalDatasetInfo> GetInCurrentTransactionAsync(long id, CancellationToken t = default) => inner.GetInCurrentTransactionAsync(id, t);
        public Task<HistoricalDayWriteReceipt> WriteDayAsync(long id, HistoricalCalculatedDay day, CancellationToken t = default) => inner.WriteDayAsync(id, day, t);
        public async Task<HistoricalDayWriteReceipt> WriteJobDayAsync(long id, HistoricalCalculatedDay day, CancellationToken t = default)
        {
            var receipt = await inner.WriteJobDayAsync(id, day, t); control.Add(day.AsOfDateExclusive);
            if (control.AfterWrite is { } callback) await callback(id, day, t); return receipt;
        }
    }

    private static ServiceProvider Provider(string connection, WeeklyPilotMeasurements meter,
        HistoricalWeeklyPilotFixture.Fixture? fixture = null, Control? control = null)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddApplication(); services.AddInfrastructure(config);
        services.AddSingleton<TimeProvider>(new HistoricalWeeklyPilotFixture.Clock());
        services.AddScoped(_ => Context(connection, meter));
        // Step18/19 compare the retained-roster v1 contract on both paths; v2 full exclusion has separate tests.
        services.AddScoped<IHistoricalCardSourceService>(scope => new HistoricalCardSourceService(
            scope.GetRequiredService<NbaDbContext>(), scope.GetRequiredService<ISeasonCardManifestBuilder>(),
            scope.GetRequiredService<ICardInputReader>(), scope.GetRequiredService<ICardPersistenceStore>(),
            scope.GetRequiredService<TimeProvider>(), HistoricalExclusionPolicy.Legacy));
        if (fixture is not null) services.AddSingleton(fixture.SeasonManifest);
        if (control is not null) { services.AddScoped<HistoricalPlayerDatasetStore>(); services.AddScoped<IHistoricalPlayerDatasetStore>(s => new ControlledStore(s.GetRequiredService<HistoricalPlayerDatasetStore>(), control)); }
        return services.BuildServiceProvider();
    }
    private static NbaDbContext Context(string connection, WeeklyPilotMeasurements meter)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba")).AddInterceptors(meter);
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    private static async Task<T> Call<T>(IServiceProvider provider, Func<IServiceProvider, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider); }
    private static Task<HistoricalDatasetJobInfo> Enqueue(IServiceProvider p, HistoricalWeeklyPilotFixture.Fixture f, long source, string key) => Call(p, s => s.GetRequiredService<IHistoricalDatasetQueue>().EnqueueAsync(new(f.SeasonEndYear, source, f.PublicationId, f.FromDate, f.ToDate, key)));
    private static Task<HistoricalDatasetJobInfo> Job(IServiceProvider p, long id) => Call(p, s => s.GetRequiredService<IHistoricalDatasetQueue>().GetJobAsync(id));
    private static Task<long?> Process(IServiceProvider p) => Call(p, s => s.GetRequiredService<IHistoricalDatasetJobProcessor>().ProcessNextAsync(CancellationToken.None));
    private static Task<HistoricalDatasetPublicationInfo> Publish(IServiceProvider p, long job) => Call(p, s => s.GetRequiredService<IHistoricalDatasetPublicationService>().PublishAsync(job));
    private static async Task<IReadOnlyList<HistoricalModelPlayerDay>> ModelRows(IServiceProvider provider, HistoricalWeeklyPilotFixture.Fixture fixture, long dataset)
    {
        var result = new List<HistoricalModelPlayerDay>(); HistoricalModelReadCursor? cursor = null; string? manifest = null;
        do
        {
            var batch = await Call(provider, s => s.GetRequiredService<IHistoricalModelReader>().ReadAsync(
                new(dataset, fixture.FromDate, fixture.ToDate, BatchSize: 100, After: cursor, ExpectedManifestHash: manifest)));
            manifest ??= batch.Dataset.ManifestHash; result.AddRange(batch.Items); cursor = batch.NextCursor;
        } while (cursor is not null);
        return result;
    }
    private static WeeklyPilotPhase WithoutValue<T>(WeeklyPilotPhase<T> value) => new(value.Name, value.ElapsedMilliseconds, value.Commands);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); _checks++; }

    private sealed record TableSize(long Rows, long RowJsonUtf8Bytes, long RelationBytes);
    private sealed record StorageSize(IReadOnlyDictionary<string, TableSize> Tables, long RawObservationPayloadUtf8Bytes, long DailyResultPayloadUtf8Bytes);
    private static async Task<StorageSize> Storage(string connection)
    {
        var rows = new Dictionary<string, TableSize>();
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        foreach (var table in Tables)
        {
            await using var command = new NpgsqlCommand($"SELECT count(*),coalesce(sum(octet_length(to_jsonb(t)::text)),0)::bigint,pg_total_relation_size('ml.{table}') FROM ml.{table} t", c);
            await using var reader = await command.ExecuteReaderAsync(); await reader.ReadAsync(); rows[table] = new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
        }
        var raw = long.Parse(await Scalar(connection, "SELECT coalesce(sum(octet_length(input_json::text)+octet_length(provenance_json::text)),0)::bigint FROM ml.card_input_rows"), CultureInfo.InvariantCulture);
        var daily = long.Parse(await Scalar(connection, "SELECT coalesce(sum(octet_length(payload_json::text)),0)::bigint FROM ml.player_season_daily_states"), CultureInfo.InvariantCulture);
        return new(rows, raw, daily);
    }
    private static StorageSize Delta(StorageSize before, StorageSize after) => new(after.Tables.ToDictionary(p => p.Key,
        p => new TableSize(p.Value.Rows - before.Tables[p.Key].Rows, p.Value.RowJsonUtf8Bytes - before.Tables[p.Key].RowJsonUtf8Bytes,
            p.Value.RelationBytes - before.Tables[p.Key].RelationBytes)), after.RawObservationPayloadUtf8Bytes - before.RawObservationPayloadUtf8Bytes,
        after.DailyResultPayloadUtf8Bytes - before.DailyResultPayloadUtf8Bytes);
    private static async Task<string> Scalar(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var command = new NpgsqlCommand(sql, c); return Convert.ToString(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture)!; }
    private static async Task Execute(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var command = new NpgsqlCommand(sql, c); await command.ExecuteNonQueryAsync(); }
    private static async Task<string> PrefixFingerprint(string connection, long dataset, DateOnly last)
    {
        var predicate = $"p.dataset_id={dataset} AND p.as_of_date_exclusive<=DATE '{last:yyyy-MM-dd}'";
        var hashes = new List<string>();
        foreach (var query in new[]
        {
            $"SELECT to_jsonb(p) j FROM ml.historical_dataset_days p WHERE {predicate}",
            $"SELECT to_jsonb(p) j FROM ml.historical_player_days p WHERE {predicate}",
            $"SELECT to_jsonb(w) j FROM ml.historical_player_windows w JOIN ml.historical_player_days p USING(player_day_id) WHERE {predicate}",
            $"SELECT to_jsonb(h) j FROM ml.historical_player_window_halves h JOIN ml.historical_player_days p USING(player_day_id) WHERE {predicate}"
        }) hashes.Add(await Scalar(connection, $"SELECT count(*)::text||':'||md5(coalesce(string_agg(row_hash,'' ORDER BY row_hash),'')) FROM (SELECT md5(j::text) row_hash FROM ({query}) rows) hashes"));
        return Digest(hashes);
    }
    private static async Task<string> CanonicalFingerprint(string connection)
    {
        var values = new List<(string Schema, string Name)>();
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT table_schema,table_name FROM information_schema.tables WHERE table_schema IN ('nba','ml') AND table_type='BASE TABLE' ORDER BY 1,2", c);
        await using var reader = await command.ExecuteReaderAsync(); while (await reader.ReadAsync()) values.Add((reader.GetString(0), reader.GetString(1)));
        await reader.DisposeAsync();
        var hashes = new List<string>();
        foreach (var (schema, name) in values)
        {
            var table = QuoteIdentifier(schema) + "." + QuoteIdentifier(name);
            hashes.Add(table + ":" + await Scalar(connection, $"SELECT count(*)::text||':'||md5(coalesce(string_agg(row_hash,'' ORDER BY row_hash),'')) FROM (SELECT md5(to_jsonb(t)::text) row_hash FROM {table} t) h"));
        }
        return Digest(hashes);
    }
    private static async Task<string> MlFingerprint(string connection)
    {
        var values = new List<string>();
        foreach (var table in Tables) values.Add(table + ":" + await Scalar(connection,
            $"SELECT count(*)::text||':'||md5(coalesce(string_agg(row_hash,'' ORDER BY row_hash),'')) FROM (SELECT md5(to_jsonb(t)::text) row_hash FROM ml.{table} t) h"));
        return Digest(values);
    }
    private static string QuoteIdentifier(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";
}

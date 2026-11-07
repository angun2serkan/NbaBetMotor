using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;
using static HistoricalCleanupVerification;

/// <summary>Durable cleanup is exercised only against disposable, synthetic databases.</summary>
internal static class HistoricalCleanupJobVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private const string Api = "/api/player-cards/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private static int _checks;

    public static async Task RunRegressionsAsync(string connection)
    {
        if (new NpgsqlConnectionStringBuilder(connection).Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Cleanup regressions require an isolated workflow database.");
        await using (var db = Context(connection)) await db.Database.MigrateAsync();
        await EfCoreVerification.RunAsync(connection);
        await PlayerCardPersistenceVerification.RunAsync(connection);
        await HistoricalDatasetStorageVerification.RunAsync(connection);
        await HistoricalDatasetSourceVerification.RunAsync(connection);
        await HistoricalPlayerDayVerification.RunAsync(connection);
        await HistoricalDatasetQueueVerification.RunAsync(connection);
        await HistoricalDatasetRuntimeVerification.RunAsync(connection);
        await HistoricalWorkerVerification.RunAsync(connection);
        await HistoricalDatasetPublicationVerification.RunAsync(connection);
        await HistoricalModelReadVerification.RunAsync(connection);
        await HistoricalReadApiVerification.RunAsync(connection);
        await HistoricalProductionApiVerification.RunAsync(connection);
        await DailyCardWorkerVerification.RunAsync(connection);
        await AnnualCardManagementVerification.RunAsync(connection);
        Console.WriteLine("Durable cleanup affected regressions verification passed: EF, storage/source, production queue/runtime/worker/publication, read/API and daily/annual workers.");
    }

    public static async Task RunInSeparateProcessAsync(string connection)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(typeof(HistoricalCleanupJobVerification).Assembly.Location);
        start.ArgumentList.Add("--historical-cleanup-only");
        start.Environment["NBA_SCRAPE_TEST_CONNECTION_STRING"] = connection;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cleanup verification process did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var output = await stdout; var error = await stderr;
        if (process.ExitCode != 0)
        {
            var settings = new NpgsqlConnectionStringBuilder(connection);
            var diagnostic = output + error;
            foreach (var secret in new[] { connection, settings.Password })
                if (!string.IsNullOrEmpty(secret)) diagnostic = diagnostic.Replace(secret, "[redacted]", StringComparison.Ordinal);
            throw new InvalidOperationException("Isolated durable cleanup verification failed: " + diagnostic);
        }
        Console.Write(output);
    }

    public static async Task RunAsync(string connection)
    {
        var settings = new NpgsqlConnectionStringBuilder(connection);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Durable cleanup verification requires an isolated workflow database.");
        _checks = 0;
        var database = Prefix + "cleanup_jobs_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connection); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = database;
        var isolated = settings.ConnectionString;
        object? scale = null;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await using (var db = Context(isolated))
            {
                await db.Database.MigrateAsync();
                var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
                await db.GetService<IMigrator>().MigrateAsync(applied[^2]);
                await db.Database.MigrateAsync();
                Check((await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(applied), "Empty durable cleanup migration down/up changed migration history.");
            }
            await using var seed = Provider(isolated);
            var fixture = await HistoricalPlayerDayVerification.SeedAsync(isolated, seed);
            await using var provider = Provider(isolated, fixture);
            var source = (await Call<IHistoricalCardSourceService, HistoricalSourceCaptureResult>(provider, s => s.CaptureAsync(2024))).Source;
            var input = await Call<IHistoricalCalculationInputReader, HistoricalCalculationInput>(provider, s => s.LoadAsync(source.SourceId, fixture.PublicationId));
            var published = await Enqueue(provider, input, 1, 5, "durable-published-keep");
            await Call<IHistoricalDatasetJobProcessor, long?>(provider, s => s.ProcessNextAsync(default));
            var preparedPreview = await Preview(provider, published.JobId);
            Check(!preparedPreview.CanDelete, "Prepared data was offered for deletion.");
            await Reject(() => Accept(isolated, published.JobId, preparedPreview, "prepared-denied"), "Prepared data was accepted for cleanup.");
            await Call<IHistoricalDatasetPublicationService, HistoricalDatasetPublicationInfo>(provider, s => s.PublishAsync(published.JobId));
            var publishedPreview = await Preview(provider, published.JobId);
            Check(!publishedPreview.CanDelete, "Published data was offered for deletion.");
            await Reject(() => Accept(isolated, published.JobId, publishedPreview, "published-denied"), "Published data was accepted for cleanup.");
            var publishedBefore = await DatasetFingerprint(isolated, published.Dataset.DatasetId);
            var protectedBefore = await ProtectedFingerprint(isolated);

            await VerifyLifecycle(provider, isolated, input);
            await VerifyUnbound(provider, isolated, input);
            await VerifyBackgroundWorker(provider, isolated, input);
            if (Environment.GetEnvironmentVariable("NBA_CLEANUP_SKIP_SCALE") != "1")
                scale = await VerifyScale(provider, isolated, input, published.Dataset.DatasetId);

            Check(await ProtectedFingerprint(isolated) == protectedBefore, "Cleanup modified raw sources, annual references, canonical data or profiles.");
            Check(await DatasetFingerprint(isolated, published.Dataset.DatasetId) == publishedBefore, "Cleanup modified the published sibling dataset.");
            await using (var db = Context(isolated))
            {
                var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
                var before = await FullFingerprint(isolated);
                await Reject(() => db.GetService<IMigrator>().MigrateAsync(migrations[^2]), "Downgrade discarded durable cleanup history.");
                Check((await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(migrations) && await FullFingerprint(isolated) == before,
                    "Rejected downgrade changed durable history or data.");
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        var report = new
        {
            reportVersion = "historical-cleanup-jobs-v1", passed = true, checks = _checks,
            generatedAtUtc = DateTimeOffset.UtcNow, elapsedSeconds = stopwatch.Elapsed.TotalSeconds,
            isolation = "Fresh nba_scrape_workflow_test_cleanup_jobs_<random> database; synthetic data only; removed in finally.",
            coverage = new[] { "202 acceptance and rediscovery", "no-delete cancellation", "partial pause/resume/failure", "transaction rollback", "lease expiry and stale epoch", "fake GUC/direct SQL denial", "request-key tombstones", "published/raw preservation", "shared admission availability", "concurrent unrelated production" },
            scale
        };
        var reportPath = Environment.GetEnvironmentVariable("NBA_CLEANUP_REPORT");
        if (!string.IsNullOrWhiteSpace(reportPath)) await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, Json) + Environment.NewLine);
        Console.WriteLine($"Historical durable cleanup verification passed: {_checks} isolated checks, {stopwatch.Elapsed.TotalSeconds:F2}s; no real cleanup started.");
    }

    private static async Task VerifyLifecycle(IServiceProvider provider, string connection, HistoricalCalculationInput input)
    {
        var partial = await Stopped(provider, connection, input, 1, 4, "durable-partial", 2);
        var child = await Retry(provider, partial.JobId, "durable-child"); await Stop(connection, child.JobId, "interrupted");
        var latest = await Retry(provider, child.JobId, "durable-latest"); await Stop(connection, latest.JobId, "failed");
        var beforePreview = await FullFingerprint(connection);
        var preview = await Preview(provider, latest.JobId);
        Check(await FullFingerprint(connection) == beforePreview && preview.CanDelete && preview.JobIds.Count == 3,
            "Read-only preview changed data or omitted a shared retry.");
        await VerifyDirectGuards(connection, partial.Dataset.DatasetId, latest.JobId, Guid.NewGuid());
        await Reject(() => JsonSql(connection, "SELECT ml.historical_cleanup_delete(@id,@key,@fingerprint,@confirmation)",
            ("id", latest.JobId), ("key", "legacy-path-disabled"), ("fingerprint", preview.ScopeFingerprint), ("confirmation", preview.ConfirmationText)),
            "The retired synchronous function still performed a new deletion.");
        await Reject(() => JsonSql(connection, "SELECT ml.historical_cleanup_enqueue(@job,@key,@fingerprint,@confirmation)",
            ("job", latest.JobId), ("key", "forged-fingerprint"), ("fingerprint", new string('0', 64)), ("confirmation", preview.ConfirmationText)), "Forged scope fingerprint was accepted.");

        var active = await Enqueue(provider, input, 2, 3, "durable-unrelated-production");
        preview = await Preview(provider, latest.JobId);
        Check(preview.CanDelete, "Unrelated production globally blocked cleanup preview.");
        await using var app = App(connection); await app.StartAsync();
        using var client = Client(app);
        try
        {
            using var badConfirmation = await client.PostAsJsonAsync(Api + $"historical-jobs/{latest.JobId}/cleanup",
                new DeleteHistoricalDatasetRequest("bad-confirm", preview.ScopeFingerprint, "SİL"), Json);
            Check(badConfirmation.StatusCode == HttpStatusCode.BadRequest, "Incorrect confirmation text was accepted.");
            var request = new DeleteHistoricalDatasetRequest("durable-http-accepted", preview.ScopeFingerprint, preview.ConfirmationText);
            var watch = Stopwatch.StartNew();
            using var response = await client.PostAsJsonAsync(Api + $"historical-jobs/{latest.JobId}/cleanup", request, Json);
            Check(response.StatusCode == HttpStatusCode.Accepted && response.Headers.CacheControl?.NoStore is true,
                "New cleanup did not return a worker-independent no-store 202.");
            var accepted = await ReadJob(response);
            var id = Id(accepted);
            Check(Status(accepted) == "queued" && Total(accepted, "deletedCounts") == 0 && await DatasetStatus(connection, partial.Dataset.DatasetId) == "deleting",
                "Acceptance deleted rows or failed to fence the dataset.");
            Check(await ActualCounts(connection, partial.Dataset.DatasetId) == preview.Counts, "Accepting cleanup changed the stored result rows.");
            foreach (var path in new[] { $"historical-datasets/{partial.Dataset.DatasetId}/days", $"historical-datasets/{partial.Dataset.DatasetId}/days/2024-01-01/players", $"historical-datasets/{partial.Dataset.DatasetId}/model-batch?fromDate=2024-01-01&toDate=2024-01-01" })
            {
                using var partialRead = await client.GetAsync(Api + path);
                Check(partialRead.StatusCode == HttpStatusCode.Conflict, "A deleting dataset was exposed as coherent numerical data.");
            }
            Check(await Scalar(connection, "SELECT count(*) FROM ml.historical_cleanup_receipts") == 0, "Acceptance wrote a success receipt before deleting.");
            using var find = await client.GetAsync(Api + "historical-cleanups/by-request-key?key=" + request.IdempotencyKey);
            Check(find.StatusCode == HttpStatusCode.OK && Id(await ReadJob(find)) == id, "Lost 202 could not be reconciled by its original key.");
            using var list = await client.GetAsync(Api + "historical-cleanups?seasonEndYear=2024");
            var jobs = await list.Content.ReadFromJsonAsync<JsonElement>(Json);
            Check(list.StatusCode == HttpStatusCode.OK && jobs.EnumerateArray().Any(j => Id(j) == id), "Server list could not rediscover accepted cleanup.");
            using var duplicate = await client.PostAsJsonAsync(Api + $"historical-jobs/{latest.JobId}/cleanup", request, Json);
            Check(duplicate.StatusCode == HttpStatusCode.Accepted && Id(await ReadJob(duplicate)) == id, "Same-key delivery created another cleanup.");
            await Reject(() => Accept(connection, latest.JobId, preview, "second-cleanup"), "A second open cleanup was accepted for one dataset.");
            await RejectSql(connection, $"UPDATE ml.historical_cleanup_jobs SET dataset_id={active.Dataset.DatasetId} WHERE cleanup_id='{id}'", "Cleanup audit scope could be redirected to another dataset.");
            await RejectJobConflict(() => Retry(provider, latest.JobId, "retry-after-fence"), "Retry did not report a typed cleanup admission conflict.");
            await Reject(() => Enqueue(provider, input, 1, 4, "durable-partial"), "Old original key bypassed pending cleanup tombstone.");
            await Reject(() => Call<IHistoricalPlayerDatasetStore, HistoricalDayWriteReceipt>(provider,
                s => s.WriteDayAsync(partial.Dataset.DatasetId, new HistoricalPlayerDayCalculator().Calculate(input, Day(1)))),
                "An already-ready day replay bypassed the deletion fence.");

            var paused = await HttpAction(client, id, "pause");
            Check(Status(paused) == "paused" && Bool(paused, "canCancel"), "Queued cleanup could not pause without deleting.");
            Check(Status(await HttpAction(client, id, "resume")) == "queued", "Paused pre-delete job could not resume.");
            var cancelled = await HttpAction(client, id, "cancel");
            Check(Status(cancelled) == "cancelled" && Total(cancelled, "deletedCounts") == 0
                && await DatasetStatus(connection, partial.Dataset.DatasetId) == "building", "Pre-delete cancellation failed to restore the original dataset.");
            Check(await ActualCounts(connection, partial.Dataset.DatasetId) == preview.Counts, "Cancellation lost result rows.");
            preview = await Preview(provider, latest.JobId);
            var pair = await Task.WhenAll(Accept(connection, latest.JobId, preview, "durable-final-cleanup"),
                Accept(connection, latest.JobId, preview, "durable-final-cleanup"));
            var job = pair[0]; id = Id(job);
            Check(Id(pair[1]) == id, "Concurrent identical acceptance did not converge on one durable cleanup job.");
            Check(await Call<IHistoricalDatasetJobProcessor, long?>(provider, s => s.ProcessNextAsync(default)) == active.JobId,
                "An unrelated production job could not progress while cleanup was queued.");
            await Call<IHistoricalDatasetPublicationService, HistoricalDatasetPublicationInfo>(provider, s => s.PublishAsync(active.JobId));
            Check(await DatasetStatus(connection, active.Dataset.DatasetId) == "published", "Concurrent unrelated production did not publish.");

            var owner = "verification-worker-a";
            job = await Claim(connection, owner, 1);
            Check(Id(job) == id && Status(job) == "running", "Cleanup worker could not claim its durable job.");
            var oldEpoch = Number(job, "leaseEpoch");
            var expires = job.GetProperty("leaseExpiresAt").GetDateTimeOffset();
            var delay = expires - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(100);
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            var expiredFailure = await JsonSql(connection, "SELECT ml.historical_cleanup_fail(@id,@owner,@epoch,'expired_batch','Synthetic batch exceeded its lease')",
                ("id", id), ("owner", owner), ("epoch", oldEpoch));
            Check(Status(expiredFailure) == "failed" && Total(expiredFailure, "deletedCounts") == 0,
                "The same expired epoch could not record its non-destructive failure and stop a reclaim loop.");
            await Action(connection, id, "resume");
            job = await Claim(connection, owner, 1); oldEpoch = Number(job, "leaseEpoch");
            expires = job.GetProperty("leaseExpiresAt").GetDateTimeOffset();
            delay = expires - DateTimeOffset.UtcNow + TimeSpan.FromMilliseconds(100);
            if (delay > TimeSpan.Zero) await Task.Delay(delay);
            job = await Claim(connection, "verification-worker-b", 30);
            Check(Id(job) == id && Number(job, "leaseEpoch") > oldEpoch, "Expired lease was not recovered with a new epoch.");
            await Reject(() => Batch(connection, id, owner, oldEpoch, 3), "A stale worker committed after lease takeover.");
            await Reject(() => JsonSql(connection, "SELECT ml.historical_cleanup_fail(@id,@owner,@epoch,'stale_failure','Old worker error')",
                ("id", id), ("owner", owner), ("epoch", oldEpoch)), "A superseded epoch failed another worker's job.");
            owner = "verification-worker-b"; var epoch = Number(job, "leaseEpoch");
            job = await Batch(connection, id, owner, epoch, 3);
            Check(Total(job, "deletedCounts") == 0 && Text(job, "phase") == "halves", "Validation deleted rows or skipped the first child phase.");
            await VerifyDirectGuards(connection, partial.Dataset.DatasetId, latest.JobId, id);
            var beforeRollback = await DatasetFingerprint(connection, partial.Dataset.DatasetId);
            var persisted = await Get(connection, id);
            await using (var c = new NpgsqlConnection(connection))
            {
                await c.OpenAsync(); await using var tx = await c.BeginTransactionAsync();
                var inFlight = await JsonCommand(c, tx, "SELECT ml.historical_cleanup_batch(@id,@owner,@epoch,3,30)", ("id", id), ("owner", owner), ("epoch", epoch));
                Check(Total(inFlight, "deletedCounts") > 0, "Rollback fixture did not execute a destructive batch.");
                await tx.RollbackAsync();
            }
            Check(await DatasetFingerprint(connection, partial.Dataset.DatasetId) == beforeRollback
                && Total(await Get(connection, id), "deletedCounts") == Total(persisted, "deletedCounts"),
                "Rollback left deleted rows or advanced the durable checkpoint.");
            job = await Batch(connection, id, owner, epoch, 3);
            Check(Total(job, "deletedCounts") is > 0 and <= 3 && !Bool(job, "canCancel") && !job.GetProperty("destructiveStartedAt").ValueKind.Equals(JsonValueKind.Null),
                "First commit did not persist bounded progress and the irreversible boundary.");
            await Reject(() => Action(connection, id, "cancel"), "Partially deleted data could be cancelled/reopened.");
            Check(Status(await Action(connection, id, "pause")) == "pause_requested", "Running pause did not signal a boundary stop.");
            job = await Batch(connection, id, owner, epoch, 3);
            Check(Status(job) == "paused" && await DatasetStatus(connection, partial.Dataset.DatasetId) == "deleting", "Paused partial data lost its persistent fence.");
            await Action(connection, id, "resume");
            job = await Claim(connection, owner, 30); epoch = Number(job, "leaseEpoch");
            job = await JsonSql(connection, "SELECT ml.historical_cleanup_fail(@id,@owner,@epoch,'verification_failure','Synthetic interrupted worker')",
                ("id", id), ("owner", owner), ("epoch", epoch));
            Check(Status(job) == "failed" && Bool(job, "canResume") && !Bool(job, "canCancel")
                && await DatasetStatus(connection, partial.Dataset.DatasetId) == "deleting", "Partial worker error reopened data or lost resume capability.");
            await Action(connection, id, "resume");
            job = await Claim(connection, owner, 30); epoch = Number(job, "leaseEpoch");
            var previous = Total(job, "deletedCounts");
            for (var i = 0; i < 200 && Status(job) != "succeeded"; i++)
            {
                job = await Batch(connection, id, owner, epoch, 3);
                var count = Total(job, "deletedCounts");
                Check(count >= previous && count <= Total(job, "expectedCounts"), "Committed cleanup progress moved backwards or exceeded its confirmed scope."); previous = count;
            }
            Check(Status(job) == "succeeded" && job.GetProperty("receipt").ValueKind == JsonValueKind.Object
                && Total(job, "deletedCounts") == Total(job, "expectedCounts"), "Resumed cleanup did not finish with one exact receipt.");
            Check(await DatasetFingerprint(connection, partial.Dataset.DatasetId) == "{}", "Successful cleanup left numeric rows or dataset metadata.");
            Check(await Scalar(connection, $"SELECT count(*) FROM ml.historical_dataset_jobs WHERE job_id=ANY(ARRAY[{string.Join(',', preview.JobIds)}]::bigint[])") == 0,
                "Successful cleanup retained an original retry scope.");
            var replay = await Accept(connection, latest.JobId, preview, "durable-final-cleanup");
            Check(Id(replay) == id, "Request replay after physical deletion failed to return the original durable identity.");
            await Reject(() => Enqueue(provider, input, 1, 4, "durable-partial"), "Deleted original request recreated a dataset.");
            var fresh = await Enqueue(provider, input, 1, 4, "durable-explicit-new-production");
            Check(fresh.Dataset.DatasetId != partial.Dataset.DatasetId, "Fresh explicit production could not create a new distinct dataset.");
            await Stop(connection, fresh.JobId, "cancelled");
            await RejectSql(connection, $"DELETE FROM ml.historical_cleanup_jobs WHERE cleanup_id='{id}'", "Durable cleanup history could be directly erased.");
            await RejectSql(connection, $"DELETE FROM ml.historical_cleanup_receipts WHERE cleanup_id='{id}'", "Final cleanup receipt could be directly erased.");
            Check(watch.Elapsed.TotalSeconds < 60, "Small lifecycle verification unexpectedly stalled.");
        }
        finally { await app.StopAsync(); }
    }

    private static async Task VerifyUnbound(IServiceProvider provider, string connection, HistoricalCalculationInput input)
    {
        var profile = await Scalar(connection, "SELECT profile_id FROM ml.card_calculation_profiles WHERE kind='daily' ORDER BY profile_id DESC LIMIT 1");
        var id = await Scalar(connection, $"INSERT INTO ml.historical_dataset_jobs(season_end_year,from_date,to_date,reference_publication_id,profile_id,source_selection_mode,expected_source_hash,idempotency_key) VALUES(2024,'2024-01-01','2024-01-05',{input.ReferencePublicationId},{profile},'capture_expected','{new string('a',64)}','durable-unbound') RETURNING job_id");
        await Stop(connection, id, "failed");
        var preview = await Preview(provider, id);
        Check(preview.CanDelete && preview.DatasetId is null && preview.Counts.Jobs == 1 && preview.Counts.Datasets == 0, "Unbound singleton had an unsafe cleanup scope.");
        var job = await Accept(connection, id, preview, "durable-unbound-cleanup");
        await RejectJobConflict(() => Call<IHistoricalDatasetProductionQueue, long>(provider,
            s => s.RetryRequestAsync(id, new("unbound-retry-during-cleanup"))),
            "An unbound retry during queued cleanup did not report the API-mapped conflict type.");
        var cleanup = Id(job); job = await Claim(connection, "unbound-worker", 30); var epoch = Number(job, "leaseEpoch");
        for (var i = 0; i < 20 && Status(job) != "succeeded"; i++) job = await Batch(connection, cleanup, "unbound-worker", epoch, 100);
        Check(Status(job) == "succeeded" && Total(job, "deletedCounts") == 1, "Unbound cleanup removed more than its single production job.");
        await Reject(() => Call<IHistoricalDatasetProductionQueue, long>(provider,
            s => s.EnqueueCaptureAsync(new(2024, input.ReferencePublicationId, Day(1), Day(5), new string('a',64), "durable-unbound"))), "Removed capture key was not retained as a tombstone.");
    }

    private static async Task VerifyBackgroundWorker(IServiceProvider provider, string connection, HistoricalCalculationInput input)
    {
        var production = await Stopped(provider, connection, input, 3, 5, "background-cleanup-production", 1);
        var preview = await Preview(provider, production.JobId);
        var accepted = await Accept(connection, production.JobId, preview, "background-cleanup-accepted");
        var id = Id(accepted);
        // A production leader and admission transaction can exist while the independent
        // cleanup BackgroundService consumes its own lease and commits all batches.
        await using var leader = new NpgsqlConnection(connection); await leader.OpenAsync();
        await using (var command = new NpgsqlCommand("SELECT pg_advisory_lock(186872682,1)", leader)) await command.ExecuteScalarAsync();
        await using var app = App(connection, cleanupWorker: true); await app.StartAsync();
        try
        {
            using var client = Client(app);
            var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
            JsonElement current = accepted;
            while (DateTimeOffset.UtcNow < deadline)
            {
                using var response = await client.GetAsync(Api + "historical-cleanups/" + id);
                Check(response.StatusCode == HttpStatusCode.OK && response.Headers.CacheControl?.NoStore is true, "Background cleanup status could not be polled.");
                current = await ReadJob(response);
                if (Status(current) == "succeeded") break;
                if (Status(current) == "failed") throw new InvalidOperationException("Actual cleanup BackgroundService failed: " + current.GetRawText());
                await Task.Delay(50);
            }
            Check(Status(current) == "succeeded" && Total(current, "deletedCounts") == Total(current, "expectedCounts"),
                "Actual BackgroundService did not finish independently of the production leader/browser request.");
        }
        finally { await app.StopAsync(); }
    }

    private static async Task<object> VerifyScale(IServiceProvider provider, string connection, HistoricalCalculationInput input, long templateDataset)
    {
        var job = await Call<IHistoricalDatasetQueue, HistoricalDatasetJobInfo>(provider, s => s.EnqueueAsync(
            new(2024, input.Source.SourceId, input.ReferencePublicationId, Day(1), Day(1).AddDays(101), "cleanup-scale-root")));
        var dataset = job.Dataset.DatasetId;
        await Stop(connection, job.JobId, "failed");
        var latest = job;
        for (var i = 0; i < 3; i++) { latest = await Retry(provider, latest.JobId, "cleanup-scale-retry-" + i); await Stop(connection, latest.JobId, "failed"); }
        await SeedScale(connection, dataset, templateDataset);
        var preview = await Preview(provider, latest.JobId);
        Check(preview.Counts == new HistoricalCleanupCounts(4, 1, 102, 70402, 281608, 563216), "Scale fixture did not contain the reported 915333-row scope.");
        var protectedBefore = await ProtectedFingerprint(connection);
        var acceptedWatch = Stopwatch.StartNew();
        var cleanup = await Accept(connection, latest.JobId, preview, "cleanup-scale-accepted");
        var admissionMilliseconds = acceptedWatch.Elapsed.TotalMilliseconds;
        var id = Id(cleanup); cleanup = await Claim(connection, "scale-worker", 60); var epoch = Number(cleanup, "leaseEpoch");
        cleanup = await Batch(connection, id, "scale-worker", epoch, 5000, 60);
        var parallelProduction = await Enqueue(provider, input, 3, 4, "scale-parallel-production");
        async Task<(long? JobId, double Milliseconds)> ProduceInParallel()
        {
            var watch = Stopwatch.StartNew();
            var claimed = await Call<IHistoricalDatasetJobProcessor, long?>(provider, s => s.ProcessNextAsync(default));
            await Call<IHistoricalDatasetPublicationService, HistoricalDatasetPublicationInfo>(provider, s => s.PublishAsync(parallelProduction.JobId));
            return (claimed, watch.Elapsed.TotalMilliseconds);
        }
        var productionTask = ProduceInParallel();
        var walStart = (await JsonSql(connection, "SELECT to_jsonb(pg_current_wal_insert_lsn()::text)")).GetString()!;
        var durations = new List<double>(); var admissionProbes = new List<double>(); var phaseTimes = new Dictionary<string,double>();
        var total = Stopwatch.StartNew();
        for (var i = 0; i < 1000 && Status(cleanup) != "succeeded"; i++)
        {
            var phase = Text(cleanup, "phase");
            // Start a real batch, then independently acquire the shared production admission lock.
            var batchWatch = Stopwatch.StartNew();
            var batch = Batch(connection, id, "scale-worker", epoch, 5000, 60);
            var probe = Stopwatch.StartNew();
            await Sql(connection, "SET statement_timeout='2s'; SELECT pg_advisory_xact_lock(186872682,2)");
            admissionProbes.Add(probe.Elapsed.TotalMilliseconds);
            cleanup = await batch; durations.Add(batchWatch.Elapsed.TotalMilliseconds);
            phaseTimes[phase] = phaseTimes.GetValueOrDefault(phase) + batchWatch.Elapsed.TotalMilliseconds;
        }
        total.Stop();
        var walBytes = (await JsonSql(connection, "SELECT to_jsonb(pg_wal_lsn_diff(pg_current_wal_insert_lsn(),@start::pg_lsn)::bigint)", ("start", walStart))).GetInt64();
        Check(Status(cleanup) == "succeeded" && Total(cleanup, "deletedCounts") == 915333, "Scale cleanup did not remove every confirmed row.");
        var productionResult = await productionTask;
        Check(productionResult.JobId == parallelProduction.JobId, "Actual unrelated production did not progress while scale cleanup was running.");
        Check(await DatasetStatus(connection, parallelProduction.Dataset.DatasetId) == "published", "Concurrent scale production failed to publish.");
        Check(await DatasetFingerprint(connection, dataset) == "{}", "Scale cleanup retained physical output rows.");
        Check(await ProtectedFingerprint(connection) == protectedBefore, "Scale cleanup modified protected synthetic source/canonical rows.");
        await Sql(connection, "DELETE FROM nba.players WHERE full_name LIKE 'Cleanup scale player %'");
        return new
        {
            expected = preview.Counts, totalRows = 915333, acceptanceMilliseconds = admissionMilliseconds,
            elapsedSeconds = total.Elapsed.TotalSeconds, batchSize = 5000, batches = durations.Count,
            concurrentProductionMilliseconds = productionResult.Milliseconds,
            walBytesClusterIncludingParallelProduction = walBytes,
            maxBatchMilliseconds = durations.Max(), p95BatchMilliseconds = Percentile(durations, .95),
            maxProductionAdmissionProbeMilliseconds = admissionProbes.Max(), p95ProductionAdmissionProbeMilliseconds = Percentile(admissionProbes, .95),
            phaseMilliseconds = phaseTimes,
            fixture = "Typed rows cloned from actual writer output with realistic decimal/null fields. Only INSERT validation triggers disabled temporarily for bulk construction inside this disposable DB; all checks/FKs/indexes and production DELETE guards enabled during measurement. Canonical synthetic players removed with the database, never user data.",
            limitation = "Single local run; shared admission probes and unrelated real production verified. No whole-job legacy timing or production p95/SLO claim is inferred."
        };
    }

    private static async Task SeedScale(string connection, long dataset, long template)
    {
        // This bypass applies solely to fixture construction. Delete validation remains installed,
        // and all triggers are re-enabled before any cleanup preview or worker execution.
        var sql = $$"""
BEGIN;
ALTER TABLE ml.historical_dataset_days DISABLE TRIGGER historical_day_guard;
ALTER TABLE ml.historical_player_days DISABLE TRIGGER historical_player_day_guard;
ALTER TABLE ml.historical_player_windows DISABLE TRIGGER historical_window_guard;
ALTER TABLE ml.historical_player_window_halves DISABLE TRIGGER historical_window_half_guard;
ALTER TABLE ml.historical_dataset_days DISABLE TRIGGER aaa_historical_day_runtime_owner;
ALTER TABLE ml.historical_player_days DISABLE TRIGGER aaa_historical_player_runtime_owner;
ALTER TABLE ml.historical_player_windows DISABLE TRIGGER aaa_historical_window_runtime_owner;
ALTER TABLE ml.historical_player_window_halves DISABLE TRIGGER aaa_historical_half_runtime_owner;
CREATE TEMP TABLE cleanup_scale_players AS
  WITH added AS (INSERT INTO nba.players(full_name,shoots) SELECT 'Cleanup scale player '||g,'unknown' FROM generate_series(1,691) g RETURNING player_id)
  SELECT player_id,row_number() OVER(ORDER BY player_id)-1 AS ordinal FROM added;
CREATE TEMP TABLE cleanup_scale_days AS
  SELECT g, nextval(pg_get_serial_sequence('ml.historical_player_days','player_day_id')) AS id,
    date '2024-01-01'+(g/691)::integer AS cutoff,p.player_id
  FROM generate_series(0,70401) g JOIN cleanup_scale_players p ON p.ordinal=g%691;
CREATE TEMP TABLE cleanup_scale_player_template AS
  SELECT * FROM ml.historical_player_days WHERE dataset_id={{template}} ORDER BY as_of_date_exclusive DESC,player_day_id LIMIT 1;
CREATE TEMP TABLE cleanup_scale_window_template AS
  SELECT * FROM ml.historical_player_windows WHERE player_day_id=(SELECT player_day_id FROM cleanup_scale_player_template);
CREATE TEMP TABLE cleanup_scale_half_template AS
  SELECT * FROM ml.historical_player_window_halves WHERE player_day_id=(SELECT player_day_id FROM cleanup_scale_player_template);
INSERT INTO ml.historical_dataset_days(dataset_id,as_of_date_exclusive,status,expected_player_count,ready_at)
  SELECT {{dataset}},cutoff,'ready',count(*)::integer,now() FROM cleanup_scale_days GROUP BY cutoff;
INSERT INTO ml.historical_player_days(player_day_id,dataset_id,as_of_date_exclusive,player_id,annual_card_id,status,
  included_player_games,excluded_player_games,coverage_status,days_since_last_observation,days_since_last_participation,
  input_hash,result_hash,issues_json,team_stints_json,calculated_at) OVERRIDING SYSTEM VALUE
  SELECT d.id,{{dataset}},d.cutoff,d.player_id,NULL,t.status,t.included_player_games,t.excluded_player_games,
    t.coverage_status,t.days_since_last_observation,t.days_since_last_participation,t.input_hash,t.result_hash,
    t.issues_json,t.team_stints_json,t.calculated_at FROM cleanup_scale_days d CROSS JOIN cleanup_scale_player_template t;
DO $seed$
DECLARE columns_sql text; table_name text; template_name text;
BEGIN
  FOREACH table_name IN ARRAY ARRAY['historical_player_windows','historical_player_window_halves'] LOOP
    template_name:=CASE WHEN table_name='historical_player_windows' THEN 'cleanup_scale_window_template' ELSE 'cleanup_scale_half_template' END;
    SELECT string_agg(CASE WHEN a.attname='player_day_id' THEN 'd.id' ELSE 't.'||quote_ident(a.attname) END,',' ORDER BY a.attnum)
      INTO columns_sql FROM pg_attribute a WHERE a.attrelid=('ml.'||table_name)::regclass AND a.attnum>0 AND NOT a.attisdropped;
    EXECUTE 'INSERT INTO ml.'||quote_ident(table_name)||' SELECT '||columns_sql||' FROM cleanup_scale_days d CROSS JOIN '||template_name||' t';
  END LOOP;
END $seed$;
ALTER TABLE ml.historical_dataset_days ENABLE TRIGGER historical_day_guard;
ALTER TABLE ml.historical_player_days ENABLE TRIGGER historical_player_day_guard;
ALTER TABLE ml.historical_player_windows ENABLE TRIGGER historical_window_guard;
ALTER TABLE ml.historical_player_window_halves ENABLE TRIGGER historical_window_half_guard;
ALTER TABLE ml.historical_dataset_days ENABLE TRIGGER aaa_historical_day_runtime_owner;
ALTER TABLE ml.historical_player_days ENABLE TRIGGER aaa_historical_player_runtime_owner;
ALTER TABLE ml.historical_player_windows ENABLE TRIGGER aaa_historical_window_runtime_owner;
ALTER TABLE ml.historical_player_window_halves ENABLE TRIGGER aaa_historical_half_runtime_owner;
COMMIT;
ANALYZE ml.historical_player_days;
ANALYZE ml.historical_player_windows;
ANALYZE ml.historical_player_window_halves;
""";
        await Sql(connection, sql, 180);
    }

    private static async Task VerifyDirectGuards(string connection, long dataset, long job, Guid cleanup)
    {
        foreach (var sql in new[]
        {
            $"DELETE FROM ml.historical_dataset_jobs WHERE job_id={job}",
            $"DELETE FROM ml.historical_dataset_days WHERE dataset_id={dataset}",
            $"DELETE FROM ml.historical_player_days WHERE dataset_id={dataset}",
            $"DELETE FROM ml.historical_player_windows WHERE player_day_id IN(SELECT player_day_id FROM ml.historical_player_days WHERE dataset_id={dataset})",
            $"DELETE FROM ml.historical_player_window_halves WHERE player_day_id IN(SELECT player_day_id FROM ml.historical_player_days WHERE dataset_id={dataset})",
            $"SET LOCAL nbm.historical_cleanup_id='{cleanup}'; SET LOCAL nbm.historical_cleanup_job_id='{cleanup}'; DELETE FROM ml.historical_dataset_jobs WHERE job_id={job}",
            $"UPDATE ml.historical_player_datasets SET status='published',published_at=now(),manifest_hash='{new string('a',64)}' WHERE dataset_id={dataset}"
        }) await RejectSql(connection, sql, "Direct SQL or forged session state bypassed cleanup scope/immutability guards.");
    }

    private static Task<JsonElement> Accept(string c, long id, HistoricalCleanupPreview p, string key) => JsonSql(c,
        "SELECT ml.historical_cleanup_enqueue(@id,@key,@fingerprint,@confirmation)", ("id", id), ("key", key), ("fingerprint", p.ScopeFingerprint), ("confirmation", p.ConfirmationText));
    private static Task<JsonElement> Get(string c, Guid id) => JsonSql(c, "SELECT ml.historical_cleanup_job_json(@id)", ("id", id));
    private static Task<JsonElement> Action(string c, Guid id, string action) => JsonSql(c, "SELECT ml.historical_cleanup_action(@id,@action)", ("id", id), ("action", action));
    private static Task<JsonElement> Claim(string c, string owner, int lease) => JsonSql(c, "SELECT ml.historical_cleanup_claim(@owner,@lease)", ("owner", owner), ("lease", lease));
    private static Task<JsonElement> Batch(string c, Guid id, string owner, long epoch, int size, int lease = 30) => JsonSql(c,
        "SELECT ml.historical_cleanup_batch(@id,@owner,@epoch,@size,@lease)", ("id", id), ("owner", owner), ("epoch", epoch), ("size", size), ("lease", lease));
    private static async Task<JsonElement> ReadJob(HttpResponseMessage response)
    {
        var value = await response.Content.ReadFromJsonAsync<JsonElement>(Json);
        return value.TryGetProperty("job", out var job) ? job.Clone() : value;
    }
    private static async Task<JsonElement> HttpAction(HttpClient client, Guid id, string action)
    {
        using var response = await client.PostAsync(Api + $"historical-cleanups/{id}/{action}", null);
        Check(response.StatusCode == HttpStatusCode.OK && response.Headers.CacheControl?.NoStore is true, "Cleanup control route failed.");
        return await ReadJob(response);
    }
    private static async Task<JsonElement> JsonSql(string c, string sql, params (string Name, object Value)[] values)
    { await using var connection = new NpgsqlConnection(c); await connection.OpenAsync(); return await JsonCommand(connection, null, sql, values); }
    private static async Task<JsonElement> JsonCommand(NpgsqlConnection c, NpgsqlTransaction? tx, string sql, params (string Name, object Value)[] values)
    {
        await using var cmd = new NpgsqlCommand(sql, c, tx) { CommandTimeout = 60 };
        foreach (var (name, value) in values) cmd.Parameters.AddWithValue(name, value);
        var raw = await cmd.ExecuteScalarAsync();
        if (raw is null or DBNull) return JsonDocument.Parse("null").RootElement.Clone();
        return JsonDocument.Parse((string)raw).RootElement.Clone();
    }
    private static async Task<HistoricalCleanupCounts> ActualCounts(string c, long dataset)
    {
        var raw = await JsonSql(c, "SELECT jsonb_build_object('jobs',(SELECT count(*) FROM ml.historical_dataset_jobs WHERE dataset_id=@id),'datasets',(SELECT count(*) FROM ml.historical_player_datasets WHERE dataset_id=@id),'days',(SELECT count(*) FROM ml.historical_dataset_days WHERE dataset_id=@id),'playerDays',(SELECT count(*) FROM ml.historical_player_days WHERE dataset_id=@id),'windows',(SELECT count(*) FROM ml.historical_player_windows w JOIN ml.historical_player_days p USING(player_day_id) WHERE p.dataset_id=@id),'halves',(SELECT count(*) FROM ml.historical_player_window_halves h JOIN ml.historical_player_days p USING(player_day_id) WHERE p.dataset_id=@id))", ("id", dataset));
        return raw.Deserialize<HistoricalCleanupCounts>(Json)!;
    }
    private static async Task<string> DatasetStatus(string c, long dataset)
    { await using var connection = new NpgsqlConnection(c); await connection.OpenAsync(); await using var cmd = new NpgsqlCommand("SELECT status FROM ml.historical_player_datasets WHERE dataset_id=@id", connection); cmd.Parameters.AddWithValue("id", dataset); return (string)(await cmd.ExecuteScalarAsync())!; }
    private static Guid Id(JsonElement job) => job.GetProperty("cleanupId").GetGuid();
    private static string Status(JsonElement job) => Text(job, "status");
    private static string Text(JsonElement job, string key) => job.GetProperty(key).GetString()!;
    private static long Number(JsonElement job, string key) => job.GetProperty(key).GetInt64();
    private static bool Bool(JsonElement job, string key) => job.GetProperty(key).GetBoolean();
    private static long Total(JsonElement job, string key) => job.GetProperty(key).EnumerateObject().Sum(p => p.Value.GetInt64());
    private static double Percentile(IEnumerable<double> items, double p) { var values = items.Order().ToArray(); return values[(int)Math.Ceiling(values.Length * p) - 1]; }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); _checks++; }
    private static async Task Reject(Func<Task> action, string message)
    { try { await action(); } catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException or DbUpdateException or PostgresException) { _checks++; return; } throw new InvalidOperationException(message); }
    private static async Task RejectJobConflict(Func<Task> action, string message)
    { try { await action(); } catch (DailyCardJobConflictException) { _checks++; return; } throw new InvalidOperationException(message); }
    private static async Task RejectSql(string c, string sql, string message)
    {
        await using var connection = new NpgsqlConnection(c); await connection.OpenAsync(); await using var tx = await connection.BeginTransactionAsync(); var rejected = false;
        try { await using var cmd = new NpgsqlCommand(sql, connection, tx); await cmd.ExecuteNonQueryAsync(); } catch (PostgresException) { rejected = true; } finally { await tx.RollbackAsync(); }
        Check(rejected, message);
    }
    private static async Task Sql(string c, string sql, int timeout = 30)
    { await using var connection = new NpgsqlConnection(c); await connection.OpenAsync(); await using var cmd = new NpgsqlCommand(sql, connection) { CommandTimeout = timeout }; await cmd.ExecuteNonQueryAsync(); }
    private static async Task<long> Scalar(string c, string sql)
    { await using var connection = new NpgsqlConnection(c); await connection.OpenAsync(); await using var cmd = new NpgsqlCommand(sql, connection); return Convert.ToInt64(await cmd.ExecuteScalarAsync()); }
}

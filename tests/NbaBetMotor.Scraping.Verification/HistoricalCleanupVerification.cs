using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

/// <summary>Permanent cleanup is exercised only in a disposable database with synthetic data.</summary>
internal static class HistoricalCleanupVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private const string Root = "/api/player-cards/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static int _checks;

    public static async Task RunInSeparateProcessAsync(string connectionString)
    {
        var start = new ProcessStartInfo("dotnet") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add(typeof(HistoricalCleanupVerification).Assembly.Location);
        start.ArgumentList.Add("--historical-cleanup-only");
        start.Environment["NBA_SCRAPE_TEST_CONNECTION_STRING"] = connectionString;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Cleanup verification process did not start.");
        var output = process.StandardOutput.ReadToEndAsync(); var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stdout = await output; var stderr = await error;
        if (process.ExitCode != 0)
        {
            var settings = new NpgsqlConnectionStringBuilder(connectionString);
            var diagnostics = stdout + stderr;
            foreach (var secret in new[] { connectionString, settings.Password })
                if (!string.IsNullOrEmpty(secret)) diagnostics = diagnostics.Replace(secret, "[redacted]", StringComparison.Ordinal);
            throw new InvalidOperationException("Isolated cleanup verification failed: " + diagnostics);
        }
        Console.Write(stdout);
    }

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Cleanup checks require an isolated workflow database.");
        _checks = 0;
        var name = Prefix + "cleanup_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var command = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await command.ExecuteNonQueryAsync();
        settings.Database = name;
        var isolated = settings.ConnectionString;
        try
        {
            await using (var db = Context(isolated)) await db.Database.MigrateAsync();
            await VerifyEmptyMigrationRoundTrip(isolated);
            await using var seed = Provider(isolated);
            var fixture = await HistoricalPlayerDayVerification.SeedAsync(isolated, seed);
            await using var provider = Provider(isolated, fixture);
            var source = (await Call<IHistoricalCardSourceService, HistoricalSourceCaptureResult>(provider, s => s.CaptureAsync(2024))).Source;
            var input = await Call<IHistoricalCalculationInputReader, HistoricalCalculationInput>(provider, s => s.LoadAsync(source.SourceId, fixture.PublicationId));
            var published = await Enqueue(provider, input, 1, 5, "cleanup-published-keep");
            await Call<IHistoricalDatasetJobProcessor, long?>(provider, s => s.ProcessNextAsync(default));
            var prepared = await Preview(provider, published.JobId);
            Check(!prepared.CanDelete && prepared.Blockers.Count > 0, "Prepared production was offered for deletion.");
            await RejectConflict(() => Delete(provider, published.JobId, Request(prepared, "prepared-delete")), "Prepared production was deleted.");
            await Call<IHistoricalDatasetPublicationService, HistoricalDatasetPublicationInfo>(provider, s => s.PublishAsync(published.JobId));
            var publishedPreview = await Preview(provider, published.JobId);
            Check(!publishedPreview.CanDelete, "Published data was offered for deletion.");
            await RejectConflict(() => Delete(provider, published.JobId, Request(publishedPreview, "published-delete")), "Published data was deleted.");
            var publishedFingerprint = await DatasetFingerprint(isolated, published.Dataset.DatasetId);
            var protectedBefore = await ProtectedFingerprint(isolated);

            var partial = await Stopped(provider, isolated, input, 1, 4, "cleanup-partial", 2);
            var child = await Retry(provider, partial.JobId, "cleanup-child"); await Stop(isolated, child.JobId, "interrupted");
            var latest = await Retry(provider, child.JobId, "cleanup-latest"); await Stop(isolated, latest.JobId, "cancelled");
            var beforePreview = await FullFingerprint(isolated);
            var preview = await Preview(provider, latest.JobId);
            Check(await FullFingerprint(isolated) == beforePreview, "Cleanup preview created or modified durable rows.");
            Check(preview.CanDelete && preview.DatasetId == partial.Dataset.DatasetId
                && preview.JobIds.Order().SequenceEqual(new[] { partial.JobId, child.JobId, latest.JobId }.Order()),
                "Cleanup scope did not include every stopped attempt sharing the exact partial dataset.");
            Check(preview.Counts.Jobs == 3 && preview.Counts.Datasets == 1 && preview.Counts.Days == 2
                && preview.Counts.PlayerDays > 0 && preview.Counts.Windows == preview.Counts.PlayerDays * 4
                && preview.Counts.Halves == preview.Counts.PlayerDays * 8,
                "Preview counts do not describe the physically stored partial results.");
            await VerifyDirectGuards(isolated, partial.Dataset.DatasetId, latest.JobId);
            await VerifyInvalidRequests(provider, latest.JobId, preview);
            Check(await FullFingerprint(isolated) == beforePreview, "Rejected direct/invalid cleanup changed rows.");

            // An unrelated active job must prevent cleanup as well, so the long delete never
            // competes with source capture/calculation/publication under the shared worker.
            var active = await Enqueue(provider, input, 2, 3, "cleanup-active-blocker");
            var blocked = await Preview(provider, latest.JobId);
            Check(!blocked.CanDelete && blocked.Blockers.Count > 0, "Cleanup ignored an active production job.");
            await RejectConflict(() => Delete(provider, latest.JobId, Request(preview, "active-delete")), "Cleanup ran while production was active.");
            await Call<IHistoricalDatasetQueue, HistoricalDatasetJobInfo>(provider, s => s.CancelAsync(active.JobId));
            var otherScope = await Preview(provider, active.JobId);
            await RejectConflict(() => Delete(provider, active.JobId, Request(otherScope, "wrong-scope-delete") with { ExpectedFingerprint = preview.ScopeFingerprint }),
                "A valid fingerprint from another dataset authorized deletion of the wrong target.");

            // A newly admitted retry invalidates the preview even after that retry stops.
            var stale = await Preview(provider, latest.JobId);
            var extra = await Retry(provider, latest.JobId, "cleanup-extra"); await Stop(isolated, extra.JobId, "failed");
            var beforeStale = await FullFingerprint(isolated);
            await RejectConflict(() => Delete(provider, latest.JobId, Request(stale, "stale-delete")), "An old preview deleted a newly changed retry scope.");
            Check(await FullFingerprint(isolated) == beforeStale, "Stale preview rejection changed data.");
            preview = await Preview(provider, extra.JobId);
            Check(preview.CanDelete && preview.JobIds.Count == 4 && preview.ScopeFingerprint != stale.ScopeFingerprint,
                "A changed retry scope did not produce a new reviewable fingerprint.");
            using (var cancelled = new CancellationTokenSource())
            {
                cancelled.Cancel();
                var abortBefore = await FullFingerprint(isolated);
                try
                {
                    await Call<IHistoricalDatasetCleanupService, HistoricalCleanupReceipt>(provider,
                        s => s.DeleteAsync(extra.JobId, Request(preview, "aborted-delete"), cancelled.Token));
                    throw new InvalidOperationException("A request cancelled before execution committed deletion.");
                }
                catch (OperationCanceledException) { _checks++; }
                Check(await FullFingerprint(isolated) == abortBefore, "Aborted cleanup changed rows or left a receipt.");
            }

            await VerifyRollback(isolated, provider, extra.JobId, preview);
            await using var app = App(isolated);
            await app.StartAsync();
            using var client = Client(app);
            try
            {
                var httpBefore = await FullFingerprint(isolated);
                using var get = await client.GetAsync(Root + $"historical-jobs/{extra.JobId}/cleanup-preview");
                Check(get.StatusCode == HttpStatusCode.OK && get.Headers.CacheControl?.NoStore is true,
                    "The read-only cleanup preview failed without a running production worker or lost no-store.");
                var httpPreview = await get.Content.ReadFromJsonAsync<HistoricalCleanupPreview>(Json) ?? throw new InvalidOperationException("Missing preview.");
                Check(httpPreview.ScopeFingerprint == preview.ScopeFingerprint && await FullFingerprint(isolated) == httpBefore,
                    "HTTP preview changed the scope or created data.");
                await HttpError(client, extra.JobId, Request(preview, "bad-confirm") with { Confirmation = "SİL" }, HttpStatusCode.BadRequest);
                await HttpError(client, published.JobId, Request(publishedPreview, "published-http"), HttpStatusCode.Conflict);
                using var invalidId = await client.GetAsync(Root + "historical-jobs/0/cleanup-preview");
                Check(invalidId.StatusCode == HttpStatusCode.BadRequest, "Invalid cleanup identity was accepted.");
                using var missing = await client.GetAsync(Root + "historical-jobs/9223372036854775807/cleanup-preview");
                Check(missing.StatusCode == HttpStatusCode.NotFound, "Missing cleanup scope did not return 404.");
                Check(await FullFingerprint(isolated) == httpBefore, "Rejected HTTP cleanup created a receipt or changed rows.");
                var request = Request(httpPreview, "cleanup-confirmed-http");
                using var response = await client.PostAsJsonAsync(Root + $"historical-jobs/{extra.JobId}/cleanup", request, Json);
                Check(response.StatusCode == HttpStatusCode.OK && response.Headers.CacheControl?.NoStore is true,
                    "Confirmed permanent cleanup failed without production-worker readiness.");
                var receipt = await response.Content.ReadFromJsonAsync<HistoricalCleanupReceipt>(Json) ?? throw new InvalidOperationException("Missing receipt.");
                Check(receipt.CleanupId != Guid.Empty && receipt.DeletedDatasetId == partial.Dataset.DatasetId
                    && receipt.DeletedJobIds.Order().SequenceEqual(preview.JobIds.Order()) && receipt.Counts == preview.Counts,
                    "Cleanup receipt does not describe the complete confirmed deletion.");
                Check(await DatasetFingerprint(isolated, partial.Dataset.DatasetId) == "{}", "Partial historical result rows remain after successful cleanup.");
                await using (var db = Context(isolated))
                    Check(!await db.HistoricalDatasetJobs.AnyAsync(j => preview.JobIds.Contains(j.JobId)), "A shared retry audit survived partial cleanup.");
                var replay = await Delete(provider, extra.JobId, request);
                Check(replay.Reused && replay.CleanupId == receipt.CleanupId && replay.Counts == receipt.Counts
                    && replay.DeletedAt == receipt.DeletedAt, "Retrying an uncertain deletion failed to return its original receipt.");
                await RejectConflict(() => Delete(provider, extra.JobId, request with { ExpectedFingerprint = new string('0',64) }),
                    "An idempotent key replay accepted different confirmation-scope content.");
                var otherPreview = await Preview(provider, active.JobId);
                await RejectConflict(() => Delete(provider, active.JobId, Request(otherPreview, request.IdempotencyKey)),
                    "A deletion idempotency key was reused for a different target.");
                var beforeOriginalReplay = await FullFingerprint(isolated);
                await RejectJobConflict(() => Enqueue(provider, input, 1, 4, "cleanup-partial"),
                    "Resending the deleted original start key recreated its cleaned dataset.");
                await RejectJobConflict(() => Retry(provider, active.JobId, "cleanup-child"),
                    "A removed retry key was reused against another stopped parent.");
                await RejectJobConflict(() => Retry(provider, latest.JobId, "cleanup-extra"),
                    "A removed retry request key was not recognized after its parent disappeared.");
                Check(await FullFingerprint(isolated) == beforeOriginalReplay,
                    "Rejected original-key replays created profiles, work or numeric rows.");
                var fresh = await Enqueue(provider, input, 1, 4, "cleanup-fresh-after-delete");
                Check(fresh.JobId != partial.JobId && fresh.Dataset.DatasetId != partial.Dataset.DatasetId,
                    "A fresh explicit production request could not create a distinct dataset after cleanup.");
                await Stop(isolated, fresh.JobId, "cancelled");
                await Delete(provider, fresh.JobId, Request(await Preview(provider, fresh.JobId), "cleanup-fresh-explicit"));
                await RejectSql(isolated, $"DELETE FROM ml.historical_cleanup_receipts WHERE cleanup_id='{receipt.CleanupId}'", "Deletion receipt audit was mutable.");
                await Reject(() => Call<IHistoricalPlayerDatasetStore, HistoricalDayWriteReceipt>(provider,
                    s => s.WriteJobDayAsync(extra.JobId, new HistoricalPlayerDayCalculator().Calculate(input, Day(3)))),
                    "A stale historical producer rewrote the deleted dataset.");
                using var deletedGet = await client.GetAsync(Root + $"historical-jobs/{extra.JobId}/cleanup-preview");
                Check(deletedGet.StatusCode == HttpStatusCode.NotFound, "Deleted job remained visible as a live cleanup target.");
            }
            finally { await app.StopAsync(); }
            await VerifyConcurrency(provider, isolated, input);
            await VerifyUnbound(provider, isolated, input);
            Check(await ProtectedFingerprint(isolated) == protectedBefore,
                "Cleanup changed canonical NBA data, shared raw sources/snapshots, annual cards/publications or profiles.");
            Check(await DatasetFingerprint(isolated, published.Dataset.DatasetId) == publishedFingerprint,
                "Cleanup changed another published dataset sharing the same raw source/reference.");
            await using (var db = Context(isolated))
            {
                var migrations = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
                var before = await FullFingerprint(isolated);
                await Reject(() => db.GetService<IMigrator>().MigrateAsync(migrations[^2]), "Migration downgrade erased permanent deletion receipts.");
                Check((await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(migrations) && await FullFingerprint(isolated) == before,
                    "A refused cleanup migration downgrade changed schema history or data.");
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical cleanup verification passed: {_checks} isolated checks for physical deletion, exact shared scope, preserved sources/publications, stale previews, transactional rollback, guarded SQL, worker-independent HTTP and idempotent receipts.");
    }

    private static async Task VerifyEmptyMigrationRoundTrip(string connection)
    {
        await using var db = Context(connection);
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        await db.GetService<IMigrator>().MigrateAsync(applied[^2]);
        Check((await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(applied[..^1]), "Empty cleanup migration did not roll back cleanly.");
        await db.Database.MigrateAsync();
        Check((await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(applied), "Cleanup migration failed its empty down/up roundtrip.");
    }

    private static async Task VerifyConcurrency(IServiceProvider provider, string connection, HistoricalCalculationInput input)
    {
        foreach (var deleteFirst in new[] { true, false })
        {
            var firstDay = deleteFirst ? 3 : 4;
            var job = await Stopped(provider, connection, input, firstDay, 5,
                "cleanup-race-" + deleteFirst, 1);
            var preview = await Preview(provider, job.JobId);
            Check(preview.CanDelete, "The concurrency fixture is not a stopped removable scope.");
            await using var blocker = new NpgsqlConnection(connection); await blocker.OpenAsync();
            await using var transaction = await blocker.BeginTransactionAsync();
            await using (var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(186872682,2)", blocker, transaction))
                await command.ExecuteNonQueryAsync();
            Task<Outcome<HistoricalCleanupReceipt>> deletion;
            Task<Outcome<HistoricalDatasetJobInfo>> retry;
            var request = Request(preview, "cleanup-race-delete-" + deleteFirst);
            if (deleteFirst)
            {
                deletion = Capture(() => Delete(provider, job.JobId, request));
                await WaitForAdmissionWaiters(connection, 1);
                retry = Capture(() => Retry(provider, job.JobId, "cleanup-race-retry-true"));
            }
            else
            {
                retry = Capture(() => Retry(provider, job.JobId, "cleanup-race-retry-false"));
                await WaitForAdmissionWaiters(connection, 1);
                deletion = Capture(() => Delete(provider, job.JobId, request));
            }
            await WaitForAdmissionWaiters(connection, 2);
            await transaction.CommitAsync();
            var deleted = await deletion; var retried = await retry;
            if (deleteFirst)
            {
                Check(deleted.Value is not null && deleted.Error is null && retried.Value is null
                    && retried.Error is KeyNotFoundException,
                    "A retry overtook confirmed deletion or recreated its deleted parent.");
                Check(await DatasetFingerprint(connection, job.Dataset.DatasetId) == "{}",
                    "A late retry left data after the admission-locked deletion won.");
            }
            else
            {
                Check(retried.Value is not null && retried.Error is null && deleted.Value is null
                    && deleted.Error is HistoricalCleanupConflictException,
                    "Deletion ignored a retry admitted ahead of it under the shared lock.");
                await Stop(connection, retried.Value!.JobId, "cancelled");
                var changed = await Preview(provider, retried.Value.JobId);
                Check(changed.JobIds.Contains(job.JobId) && changed.JobIds.Contains(retried.Value.JobId),
                    "The newly stopped retry disappeared from the cleanup review scope.");
                await Delete(provider, retried.Value.JobId, Request(changed, "cleanup-race-after-retry"));
            }
        }

        var duplicate = await Stopped(provider, connection, input, 3, 4, "cleanup-concurrent-idempotency", 1);
        var duplicatePreview = await Preview(provider, duplicate.JobId);
        var duplicateRequest = Request(duplicatePreview, "cleanup-same-key-concurrent");
        var pair = await Task.WhenAll(Delete(provider, duplicate.JobId, duplicateRequest), Delete(provider, duplicate.JobId, duplicateRequest));
        Check(pair[0].CleanupId == pair[1].CleanupId && pair.Count(r => r.Reused) == 1
            && pair.All(r => r.DeletedJobIds.SequenceEqual(duplicatePreview.JobIds)),
            "Concurrent delivery of the same cleanup request did not converge on one deletion receipt.");
    }

    private sealed record Outcome<T>(T? Value, Exception? Error);
    private static async Task<Outcome<T>> Capture<T>(Func<Task<T>> action)
    { try { return new(await action(), null); } catch (Exception e) { return new(default, e); } }
    private static async Task WaitForAdmissionWaiters(string connection, int expected)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        while (DateTimeOffset.UtcNow < deadline)
        {
            await using var command = new NpgsqlCommand("SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND pid<>pg_backend_pid() AND state='active' AND wait_event='advisory' AND (strpos(query,'historical_cleanup_delete')>0 OR strpos(query,'pg_advisory_xact_lock(186872682')>0)", c);
            if (Convert.ToInt64(await command.ExecuteScalarAsync()) >= expected) return;
            await Task.Delay(20);
        }
        throw new TimeoutException("The test requests did not queue behind the shared admission lock.");
    }

    private static async Task VerifyInvalidRequests(IServiceProvider provider, long jobId, HistoricalCleanupPreview preview)
    {
        foreach (var request in new[] { Request(preview, " "), Request(preview, "bad-fingerprint") with { ExpectedFingerprint = "bad" },
            Request(preview, "empty-confirm") with { Confirmation = "" } })
            await RejectArgument(() => Delete(provider, jobId, request), "Malformed cleanup request was accepted.");
        await RejectConflict(() => Delete(provider, jobId, Request(preview, "wrong-fingerprint") with { ExpectedFingerprint = new string('0', 64) }),
            "A forged preview fingerprint was accepted.");
    }

    private static async Task VerifyDirectGuards(string connection, long datasetId, long jobId)
    {
        foreach (var sql in new[] {
            $"DELETE FROM ml.historical_dataset_jobs WHERE job_id={jobId}",
            $"DELETE FROM ml.historical_dataset_days WHERE dataset_id={datasetId}",
            $"DELETE FROM ml.historical_player_days WHERE dataset_id={datasetId}",
            $"DELETE FROM ml.historical_player_windows WHERE player_day_id IN(SELECT player_day_id FROM ml.historical_player_days WHERE dataset_id={datasetId})",
            $"DELETE FROM ml.historical_player_window_halves WHERE player_day_id IN(SELECT player_day_id FROM ml.historical_player_days WHERE dataset_id={datasetId})",
            $"DELETE FROM ml.historical_player_datasets WHERE dataset_id={datasetId}",
            $"SET LOCAL nbm.historical_cleanup_id='00000000-0000-0000-0000-000000000001'; DELETE FROM ml.historical_dataset_jobs WHERE job_id={jobId}" })
            await RejectSql(connection, sql, "Direct SQL bypassed the exact transaction-bound cleanup scope.");
    }

    private static async Task VerifyRollback(string connection, IServiceProvider provider, long jobId, HistoricalCleanupPreview preview)
    {
        await Sql(connection, "CREATE FUNCTION ml.cleanup_test_reject() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'Cleanup atomic rollback fixture'; END $$; CREATE TRIGGER zzz_cleanup_test_reject BEFORE DELETE ON ml.historical_player_days FOR EACH ROW EXECUTE FUNCTION ml.cleanup_test_reject();");
        try
        {
            var before = await FullFingerprint(connection);
            await Reject(() => Delete(provider, jobId, Request(preview, "rollback-delete")), "Injected deletion failure was swallowed.");
            Check(await FullFingerprint(connection) == before, "Failed cleanup left deleted child rows or a committed receipt.");
        }
        finally { await Sql(connection, "DROP TRIGGER zzz_cleanup_test_reject ON ml.historical_player_days; DROP FUNCTION ml.cleanup_test_reject();"); }
    }

    private static async Task VerifyUnbound(IServiceProvider provider, string connection, HistoricalCalculationInput input)
    {
        var profileId = await Scalar(connection, "SELECT profile_id FROM ml.card_calculation_profiles WHERE kind='daily' ORDER BY profile_id DESC LIMIT 1");
        var id = await Scalar(connection, $"INSERT INTO ml.historical_dataset_jobs(season_end_year,from_date,to_date,reference_publication_id,profile_id,source_selection_mode,expected_source_hash,idempotency_key) VALUES(2024,'2024-01-01','2024-01-05',{input.ReferencePublicationId},{profileId},'capture_expected','{new string('a',64)}','cleanup-unbound') RETURNING job_id");
        await Stop(connection, id, "failed");
        var preview = await Preview(provider, id);
        Check(preview.CanDelete && preview.DatasetId is null && preview.Counts.Jobs == 1 && preview.Counts.Datasets == 0
            && preview.Counts.Days == 0 && preview.Counts.PlayerDays == 0, "Stopped unbound singleton had an unsafe cleanup scope.");
        var receipt = await Delete(provider, id, Request(preview, "unbound-delete"));
        Check(receipt.DeletedDatasetId is null && receipt.DeletedJobIds.SequenceEqual(new[] { id }), "Unbound cleanup deleted a dataset or wrong request.");
        var beforeReplay = await FullFingerprint(connection);
        await RejectJobConflict(() => Call<IHistoricalDatasetProductionQueue, long>(provider,
            s => s.EnqueueCaptureAsync(new(2024,input.ReferencePublicationId,Day(1),Day(5),new string('a',64),"cleanup-unbound"))),
            "Resending a deleted capture request silently recreated queued work.");
        Check(await FullFingerprint(connection) == beforeReplay,"Rejected capture-key replay changed durable data.");
        var parent = await Scalar(connection, $"INSERT INTO ml.historical_dataset_jobs(season_end_year,from_date,to_date,reference_publication_id,profile_id,source_selection_mode,expected_source_hash,idempotency_key) VALUES(2024,'2024-01-01','2024-01-05',{input.ReferencePublicationId},{profileId},'capture_expected','{new string('b',64)}','cleanup-unbound-chain') RETURNING job_id");
        await Stop(connection, parent, "failed");
        var child = await Call<IHistoricalDatasetProductionQueue, long>(provider, s => s.RetryRequestAsync(parent, new("cleanup-unbound-child")));
        await Stop(connection, child, "failed");
        var chain = await Preview(provider, child);
        Check(!chain.CanDelete && chain.Blockers.Count > 0, "An unbound retry chain was silently reduced to one request.");
        await RejectConflict(() => Delete(provider, child, Request(chain, "unbound-chain-delete")), "Unsafe unbound retry chain was deleted.");
        var crossingParent = await Scalar(connection, $"INSERT INTO ml.historical_dataset_jobs(season_end_year,from_date,to_date,reference_publication_id,profile_id,source_selection_mode,expected_source_hash,idempotency_key) VALUES(2024,'2024-01-02','2024-01-05',{input.ReferencePublicationId},{profileId},'capture_expected','{input.Source.SourceHash}','cleanup-crossing-parent') RETURNING job_id");
        await Stop(connection, crossingParent, "failed");
        var separate = await Call<IHistoricalPlayerDatasetStore, HistoricalDatasetPrepareResult>(provider,
            s => s.PrepareAsync(input.Source.SourceId,input.ReferencePublicationId,Day(2),Day(5)));
        var crossingChild = await Scalar(connection, $"INSERT INTO ml.historical_dataset_jobs(season_end_year,from_date,to_date,reference_publication_id,profile_id,source_selection_mode,expected_source_hash,idempotency_key,parent_job_id,source_id,dataset_id) VALUES(2024,'2024-01-02','2024-01-05',{input.ReferencePublicationId},{profileId},'capture_expected','{input.Source.SourceHash}','cleanup-crossing-child',{crossingParent},{input.Source.SourceId},{separate.Dataset.DatasetId}) RETURNING job_id");
        await Stop(connection,crossingChild,"failed");
        var crossing = await Preview(provider,crossingChild);
        Check(!crossing.CanDelete && crossing.Blockers.Count>0,"A bound dataset cleanup ignored its outside retry parent.");
        await RejectConflict(()=>Delete(provider,crossingChild,Request(crossing,"crossing-delete")),"Cross-scope retry audit was deleted.");
    }

    private static DeleteHistoricalDatasetRequest Request(HistoricalCleanupPreview preview, string key) => new(key, preview.ScopeFingerprint, preview.ConfirmationText);
    internal static Task<HistoricalCleanupPreview> Preview(IServiceProvider p, long id) => Call<IHistoricalDatasetCleanupService, HistoricalCleanupPreview>(p, s => s.PreviewAsync(id));
    internal static Task<HistoricalCleanupReceipt> Delete(IServiceProvider p, long id, DeleteHistoricalDatasetRequest request) => Call<IHistoricalDatasetCleanupService, HistoricalCleanupReceipt>(p, s => s.DeleteAsync(id, request));
    internal static Task<HistoricalDatasetJobInfo> Enqueue(IServiceProvider p, HistoricalCalculationInput input, int from, int to, string key) => Call<IHistoricalDatasetQueue, HistoricalDatasetJobInfo>(p,
        s => s.EnqueueAsync(new(2024, input.Source.SourceId, input.ReferencePublicationId, Day(from), Day(to), key)));
    internal static Task<HistoricalDatasetJobInfo> Retry(IServiceProvider p, long id, string key) => Call<IHistoricalDatasetQueue, HistoricalDatasetJobInfo>(p, s => s.RetryAsync(id, new(key)));
    internal static async Task<HistoricalDatasetJobInfo> Stopped(IServiceProvider provider, string connection, HistoricalCalculationInput input, int from, int to, string key, int days)
    {
        var job = await Enqueue(provider, input, from, to, key);
        await Sql(connection, $"UPDATE ml.historical_dataset_jobs SET status='running',started_at=now() WHERE job_id={job.JobId}");
        foreach (var day in job.Dataset.Days.Take(days))
            await Call<IHistoricalPlayerDatasetStore, HistoricalDayWriteReceipt>(provider, s => s.WriteJobDayAsync(job.JobId, new HistoricalPlayerDayCalculator().Calculate(input, day.AsOfDateExclusive)));
        await Stop(connection, job.JobId, "failed"); return job;
    }
    internal static Task Stop(string connection, long id, string status) => Sql(connection, $"UPDATE ml.historical_dataset_jobs SET status='{status}',completed_at=now(),error_code='fixture_stopped',message='Synthetic stopped work' WHERE job_id={id}");
    internal static DateOnly Day(int day) => new(2024, 1, day);
    internal static async Task<T> Call<TService,T>(IServiceProvider p, Func<TService,Task<T>> action) where TService:notnull
    { await using var scope = p.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<TService>()); }
    internal static NbaDbContext Context(string connection)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    internal static ServiceProvider Provider(string connection, HistoricalPlayerDayVerification.Fixture? fixture = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?> { ["ConnectionStrings:NbaBetMotor"]=connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddApplication(); services.AddInfrastructure(configuration);
        services.AddScoped<NbaDbContext>(_ => Context(connection));
        if(fixture is not null) services.AddSingleton<ISeasonCardManifestBuilder>(new HistoricalPlayerDayVerification.Manifest(fixture));
        return services.BuildServiceProvider();
    }
    internal static WebApplication App(string connection, bool cleanupWorker = false)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName=typeof(HistoricalPlayerCardsController).Assembly.GetName().Name, ContentRootPath=Path.GetTempPath(), EnvironmentName="Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string,string?> { ["ConnectionStrings:NbaBetMotor"]=connection });
        builder.Services.AddApplication(); builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddScoped<NbaDbContext>(_ => Context(connection));
        if (cleanupWorker)
        {
            builder.Services.Configure<HistoricalCleanupWorkerOptions>(o =>
            {
                o.BatchSize = 7; o.BatchDelayMilliseconds = 20; o.IdleDelayMilliseconds = 100;
            });
            builder.Services.AddHostedService<HistoricalCleanupWorker>();
        }
        builder.Services.AddControllers().AddApplicationPart(typeof(HistoricalPlayerCardsController).Assembly);
        var app=builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>(); app.MapControllers(); return app;
    }
    internal static HttpClient Client(WebApplication app) => new() { BaseAddress=new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()),Timeout=TimeSpan.FromSeconds(30) };
    private static async Task HttpError(HttpClient client,long job,DeleteHistoricalDatasetRequest request,HttpStatusCode status)
    { using var response=await client.PostAsJsonAsync(Root+$"historical-jobs/{job}/cleanup",request,Json); Check(response.StatusCode==status && response.Headers.CacheControl?.NoStore is true,$"Cleanup HTTP returned {response.StatusCode}, expected {status}."); }
    private static async Task RejectConflict(Func<Task> action,string message)
    { try { await action(); } catch(HistoricalCleanupConflictException) { _checks++; return; } throw new InvalidOperationException(message); }
    private static async Task RejectJobConflict(Func<Task> action,string message)
    { try { await action(); } catch(DailyCardJobConflictException) { _checks++; return; } throw new InvalidOperationException(message); }
    private static async Task RejectArgument(Func<Task> action,string message)
    { try { await action(); } catch(ArgumentException) { _checks++; return; } throw new InvalidOperationException(message); }
    private static async Task Reject(Func<Task> action,string message)
    { try { await action(); } catch(Exception e) when(e is InvalidOperationException or ArgumentException or KeyNotFoundException or DbUpdateException or PostgresException) { _checks++; return; } throw new InvalidOperationException(message); }
    private static async Task RejectSql(string connection,string sql,string message)
    {
        await using var c=new NpgsqlConnection(connection); await c.OpenAsync(); await using var tx=await c.BeginTransactionAsync(); var rejected=false;
        try { await using var cmd=new NpgsqlCommand(sql,c,tx); await cmd.ExecuteNonQueryAsync(); } catch(PostgresException) {rejected=true;} finally {await tx.RollbackAsync();}
        Check(rejected,message);
    }
    private static async Task Sql(string connection,string sql) { await using var c=new NpgsqlConnection(connection); await c.OpenAsync(); await using var cmd=new NpgsqlCommand(sql,c); await cmd.ExecuteNonQueryAsync(); }
    private static async Task<long> Scalar(string connection,string sql) { await using var c=new NpgsqlConnection(connection); await c.OpenAsync(); await using var cmd=new NpgsqlCommand(sql,c); return Convert.ToInt64(await cmd.ExecuteScalarAsync()); }
    private static void Check(bool condition,string message) { if(!condition)throw new InvalidOperationException(message);_checks++; }

    internal static async Task<string> DatasetFingerprint(string connection,long dataset)
    {
        await using var c=new NpgsqlConnection(connection); await c.OpenAsync();
        await using var command=new NpgsqlCommand($"SELECT CASE WHEN NOT EXISTS(SELECT 1 FROM ml.historical_player_datasets WHERE dataset_id={dataset}) AND NOT EXISTS(SELECT 1 FROM ml.historical_player_days WHERE dataset_id={dataset}) AND NOT EXISTS(SELECT 1 FROM ml.historical_dataset_days WHERE dataset_id={dataset}) THEN '{{}}' ELSE jsonb_build_object('dataset',(SELECT to_jsonb(d) FROM ml.historical_player_datasets d WHERE dataset_id={dataset}),'days',(SELECT jsonb_agg(to_jsonb(d) ORDER BY as_of_date_exclusive) FROM ml.historical_dataset_days d WHERE dataset_id={dataset}),'players',(SELECT jsonb_agg(to_jsonb(p) ORDER BY player_day_id) FROM ml.historical_player_days p WHERE dataset_id={dataset}),'windows',(SELECT jsonb_agg(to_jsonb(w) ORDER BY w.player_day_id,w.window_size) FROM ml.historical_player_windows w JOIN ml.historical_player_days p USING(player_day_id) WHERE p.dataset_id={dataset}),'halves',(SELECT jsonb_agg(to_jsonb(h) ORDER BY h.player_day_id,h.window_size,h.scope) FROM ml.historical_player_window_halves h JOIN ml.historical_player_days p USING(player_day_id) WHERE p.dataset_id={dataset}))::text END",c);
        return (string)(await command.ExecuteScalarAsync())!;
    }
    internal static Task<string> ProtectedFingerprint(string connection) => TablesFingerprint(connection,true);
    internal static Task<string> FullFingerprint(string connection) => TablesFingerprint(connection,false);
    internal static async Task<string> TablesFingerprint(string connection,bool protectOnly)
    {
        await using var c=new NpgsqlConnection(connection); await c.OpenAsync();
        var excluded=protectOnly ? " AND table_name NOT IN('historical_dataset_jobs','historical_player_datasets','historical_dataset_days','historical_player_days','historical_player_windows','historical_player_window_halves','historical_cleanup_receipts','historical_cleanup_jobs','historical_cleanup_batch_authorizations')" : "";
        var names=new List<(string Schema,string Table)>();
        await using(var command=new NpgsqlCommand("SELECT table_schema,table_name FROM information_schema.tables WHERE table_schema IN('nba','ml') AND table_type='BASE TABLE'"+excluded+" ORDER BY table_schema,table_name",c))
        await using(var reader=await command.ExecuteReaderAsync()) while(await reader.ReadAsync()) names.Add((reader.GetString(0),reader.GetString(1)));
        var hashes=new List<string>();
        foreach(var (schema,table) in names)
        { await using var command=new NpgsqlCommand($"SELECT count(*)::text||':'||md5(coalesce(string_agg(md5(t::text),'' ORDER BY md5(t::text)),'')) FROM {schema}.\"{table}\" t",c); hashes.Add(schema+"."+table+":"+(string)(await command.ExecuteScalarAsync())!); }
        return string.Join("|",hashes);
    }
}

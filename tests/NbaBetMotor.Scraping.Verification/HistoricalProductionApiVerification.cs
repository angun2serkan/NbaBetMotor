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
using NbaBetMotor.Infrastructure.PlayerCards;
using Npgsql;

/// <summary>Explicit production HTTP requests and actual shared-worker capture in a disposable synthetic database.</summary>
internal static class HistoricalProductionApiVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private const string Root = "/api/player-cards/";
    private const string PreviousMigration = "20261031183954_AddHistoricalDatasetPublication";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical production checks require an isolated workflow database.");
        _checks = 0;
        var name = Prefix + "hproduction_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        var isolated = settings.ConnectionString;
        try
        {
            await VerifyEmptyMigration(isolated);
            await using var seed = Provider(isolated);
            var fixture = await HistoricalPlayerDayVerification.SeedAsync(isolated, seed);
            var manifest = new Manifest(fixture);
            var firstControl = new Control(); var secondControl = new Control();
            await using var first = App(isolated, manifest, firstControl);
            await using var second = App(isolated, manifest, secondControl);
            try
            {
                await first.StartAsync();
                await firstControl.RecoveryEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                using var leader = Client(first);
                await VerifyUnavailable(isolated, leader, fixture);
                firstControl.ReleaseRecovery.TrySetResult();
                await Wait(() => first.Services.GetRequiredService<DailyCardJobWorker>().IsReady);
                await second.StartAsync();
                using var standby = Client(second);
                Check(!second.Services.GetRequiredService<DailyCardJobWorker>().IsReady,
                    "The second HTTP host became ready without the shared PostgreSQL leadership lease.");
                await VerifyUnavailable(isolated, standby, fixture);

                var preview = await Preview(leader, fixture);
                Check(preview is { CanCapture: true, ExistingSourceId: null } && preview.InputHash?.Length == 64,
                    "Production bootstrap did not begin with an unfrozen, explicitly previewed source.");
                var capture = Capture(fixture, preview.InputHash!, "production-capture-main");
                var before = await Counts(isolated);
                var pair = await Task.WhenAll(Post(leader, "historical-jobs/refresh-source", capture),
                    Post(leader, "historical-jobs/refresh-source", capture));
                var original = pair[0];
                Check(pair[0].JobId == pair[1].JobId && original is { Status: "queued", DatasetId: null, SourceId: null }
                    && original.ProfileId > 0 && original.SourceSelectionMode == "capture_expected"
                    && original.ExpectedSourceHash == capture.ExpectedSourceHash,
                    "Concurrent source refresh requests did not pin one durable capture-mode request before slow capture.");
                Check(await Counts(isolated) == before, "Capture admission performed raw capture, dataset preparation or numeric production inline.");
                var readBefore = await Fingerprint(isolated);
                var standbyRead = await Get<HistoricalJobReadInfo>(standby, $"historical-jobs/{original.JobId}");
                Check(standbyRead.JobId == original.JobId && standbyRead.DatasetId is null,
                    "A standby HTTP host could not inspect a source request independently of worker readiness.");
                Check(await Fingerprint(isolated) == readBefore, "GET inspection or worker readiness changed the queued request.");
                await VerifyConflicts(leader, capture, fixture);
                await RejectSql(isolated, $"UPDATE ml.historical_dataset_jobs SET expected_source_hash=repeat('c',64) WHERE job_id={original.JobId}",
                    "A queued capture request changed its pinned expected source hash.");
                var cancelled = await Post(leader, $"historical-jobs/{original.JobId}/cancel", new { }, HttpStatusCode.OK);
                Check(cancelled.Status == "cancelled" && cancelled.SourceId is null && cancelled.DatasetId is null,
                    "Queued capture cancellation generated raw data or required a materialized dataset.");
                await Error(leader, $"historical-jobs/{original.JobId}/cancel", new { }, HttpStatusCode.Conflict);
                await Error(leader, "historical-jobs/refresh-source", capture with { IdempotencyKey = "capture-bypass-retry" }, HttpStatusCode.Conflict);
                var retries = await Task.WhenAll(Post(leader, $"historical-jobs/{original.JobId}/retry", new RetryHistoricalDatasetRequest("production-capture-child")),
                    Post(leader, $"historical-jobs/{original.JobId}/retry", new RetryHistoricalDatasetRequest("production-capture-child")));
                Check(retries[0].JobId == retries[1].JobId && retries[0].ParentJobId == original.JobId
                    && retries[0].ExpectedSourceHash == original.ExpectedSourceHash && retries[0].ProfileId == original.ProfileId,
                    "Source retry did not retain its exact parent selection or created multiple children.");
                firstControl.Enabled = true;
                var published = await Job(leader, retries[0].JobId, "succeeded");
                Check(published.SourceId.HasValue && published.DatasetId.HasValue && published.DatasetStatus == "published"
                    && published.ReadyDayCount == 5 && published.ReadyPlayerDayCount == 15
                    && published.ExpectedSourceHash == preview.InputHash && published.ManifestHash?.Length == 64,
                    "The actual shared worker failed to capture, bind, calculate and atomically publish an initially empty historical dataset.");
                Check((await Get<HistoricalJobReadInfo>(leader, $"historical-jobs/{original.JobId}")).Status == "cancelled",
                    "Publication by a retry child changed the terminal parent audit.");
                await firstControl.Pause();
                var replayBefore = await Fingerprint(isolated);
                Check((await Post(leader, "historical-jobs/refresh-source", capture)).JobId == original.JobId
                    && (await Post(leader, $"historical-jobs/{original.JobId}/retry", new RetryHistoricalDatasetRequest("production-capture-child"))).JobId == published.JobId,
                    "A completed request replay switched to a newer job instead of its original durable identity.");
                Check(await Fingerprint(isolated) == replayBefore, "Terminal request replay changed frozen production data.");
                await VerifyFrozenApi(isolated, leader, firstControl, fixture, published);
                await VerifyChangedSource(isolated, leader, firstControl, fixture, published);
                await VerifyCaptureCommitRecovery(isolated, first.Services, leader, firstControl, fixture);
                await VerifyCaptureCancellation(isolated, leader, firstControl, manifest, fixture);
                await VerifyPublishedMigrationRefusal(isolated);
                await VerifyLegacyFrozenRetry(isolated, leader, fixture, published);
                await VerifyInvalid(leader, fixture, published);
            }
            finally
            {
                manifest.Release.TrySetResult(); firstControl.ReleaseRecovery.TrySetResult(); secondControl.ReleaseRecovery.TrySetResult();
                await second.StopAsync(); await first.StopAsync();
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical production API verification passed: {_checks} isolated checks for explicit HTTP admission, shared-worker capture, exact retries, cancellation, source-version isolation and migration audit safety.");
    }

    private static async Task VerifyUnavailable(string connection, HttpClient client, HistoricalPlayerDayVerification.Fixture fixture)
    {
        var before = await Fingerprint(connection);
        await Error(client, "historical-jobs", new EnqueueHistoricalDatasetRequest(2024, 1, fixture.PublicationId, Day(1), Day(5), "not-ready-fixed"), HttpStatusCode.ServiceUnavailable);
        await Error(client, "historical-jobs/refresh-source", Capture(fixture, new('a', 64), "not-ready-capture"), HttpStatusCode.ServiceUnavailable);
        await Error(client, "historical-jobs/1/retry", new RetryHistoricalDatasetRequest("not-ready-retry"), HttpStatusCode.ServiceUnavailable);
        await Error(client, "historical-jobs/9223372036854775807/cancel", new { }, HttpStatusCode.NotFound);
        Check(await Fingerprint(connection) == before, "An unavailable/standby worker request created a profile, source, dataset or job.");
    }

    private static async Task VerifyConflicts(HttpClient client, RefreshHistoricalSourceRequest capture, HistoricalPlayerDayVerification.Fixture fixture)
    {
        await Error(client, "historical-jobs/refresh-source", capture with { ExpectedSourceHash = new('b', 64) }, HttpStatusCode.Conflict);
        await Error(client, "historical-jobs/refresh-source", capture with { FromDate = Day(2) }, HttpStatusCode.Conflict);
        await Error(client, "historical-jobs/refresh-source", capture with { IdempotencyKey = "production-competing" }, HttpStatusCode.Conflict);
        await Error(client, "historical-jobs", new EnqueueHistoricalDatasetRequest(2024, 1, fixture.PublicationId, Day(1), Day(7), capture.IdempotencyKey), HttpStatusCode.Conflict);
        await Error(client, "annual-jobs", new StartAnnualCardJobRequest(2024, "annual-overlap"), HttpStatusCode.Conflict);
        await Error(client, "daily-jobs", new StartDailyCardJobRequest(2024, Day(1), Day(2), fixture.PublicationId, "daily-overlap"), HttpStatusCode.Conflict);
    }

    private static async Task VerifyFrozenApi(string connection, HttpClient client, Control control,
        HistoricalPlayerDayVerification.Fixture fixture, HistoricalJobReadInfo main)
    {
        var request = new EnqueueHistoricalDatasetRequest(2024, main.SourceId!.Value, fixture.PublicationId, Day(1), Day(4), "production-fixed");
        var pair = await Task.WhenAll(Post(client, "historical-jobs", request), Post(client, "historical-jobs", request));
        Check(pair[0].JobId == pair[1].JobId && pair[0].SourceId == main.SourceId && pair[0].DatasetId.HasValue
            && pair[0].SourceSelectionMode == "frozen" && pair[0].ExpectedSourceHash is null,
            "Frozen-source HTTP admission changed selection mode, source identity or duplicate-key semantics.");
        var parent = await Post(client, $"historical-jobs/{pair[0].JobId}/cancel", new { }, HttpStatusCode.OK);
        var child = await Post(client, $"historical-jobs/{parent.JobId}/retry", new RetryHistoricalDatasetRequest("production-fixed-child"));
        Check(child.ParentJobId == parent.JobId && child.SourceId == parent.SourceId && child.DatasetId == parent.DatasetId
            && child.ProfileId == parent.ProfileId && child.ReferencePublicationId == parent.ReferencePublicationId,
            "Frozen HTTP retry switched source/dataset/profile/reference dependencies.");
        control.Enabled = true; var done = await Job(client, child.JobId, "succeeded"); await control.Pause();
        Check(done.DatasetId == parent.DatasetId && (await Get<HistoricalJobReadInfo>(client, $"historical-jobs/{parent.JobId}")).Status == "cancelled",
            "Frozen retry replaced its dataset or rewrote the cancelled parent.");
        var before = await Fingerprint(connection);
        await Error(client, $"historical-jobs/{done.JobId}/cancel", new { }, HttpStatusCode.Conflict);
        await Error(client, $"historical-jobs/{done.JobId}/retry", new RetryHistoricalDatasetRequest("completed-retry"), HttpStatusCode.Conflict);
        await Error(client, "historical-jobs", request with { IdempotencyKey = "same-dataset-new-key" }, HttpStatusCode.Conflict);
        Check(await Fingerprint(connection) == before, "Conflicting completed-dataset mutations changed existing audit/results.");
    }

    private static async Task VerifyChangedSource(string connection, HttpClient client, Control control,
        HistoricalPlayerDayVerification.Fixture fixture, HistoricalJobReadInfo original)
    {
        await ChangeAssist(connection, fixture, 2);
        var preview = await Preview(client, fixture);
        Check(preview.InputHash != original.ExpectedSourceHash, "Canonical source correction did not change its preview content hash.");
        var counts = await Counts(connection);
        var request = Capture(fixture, preview.InputHash!, "production-source-drift");
        var queued = await Post(client, "historical-jobs/refresh-source", request);
        await ChangeAssist(connection, fixture, 3);
        control.Enabled = true; var failed = await Job(client, queued.JobId, "failed"); await control.Pause();
        Check(failed.ErrorCode == "historical_source_version_changed" && failed.SourceId is null && failed.DatasetId is null,
            "An unfrozen expected source drifted silently to current canonical data.");
        Check(await Counts(connection) == counts, "Rejected expected-source capture persisted a wrong raw snapshot/source or numeric dataset.");
        var retry = await Post(client, $"historical-jobs/{failed.JobId}/retry", new RetryHistoricalDatasetRequest("source-drift-child"));
        Check(retry.ExpectedSourceHash == failed.ExpectedSourceHash && retry.SourceId is null && retry.ProfileId == failed.ProfileId,
            "Retry of an unfrozen source changed its pinned expectation or profile.");
        control.Enabled = true; var repeated = await Job(client, retry.JobId, "failed"); await control.Pause();
        Check(repeated.ErrorCode == "historical_source_version_changed" && await Counts(connection) == counts,
            "A source retry captured today's different data or changed frozen production state.");
        var current = await Preview(client, fixture);
        var next = await Post(client, "historical-jobs/refresh-source", Capture(fixture, current.InputHash!, "production-new-source"));
        control.Enabled = true; var done = await Job(client, next.JobId, "succeeded"); await control.Pause();
        var source = await Get<HistoricalDatasetReadInfo>(client, $"historical-datasets/{done.DatasetId}");
        Check(done.SourceId != original.SourceId && done.DatasetId != original.DatasetId && source.SourceHash == current.InputHash
            && (await Get<HistoricalJobReadInfo>(client, $"historical-jobs/{original.JobId}")).ManifestHash == original.ManifestHash,
            "Explicit new-source production overwrote the old immutable dataset or failed to bind the newly reviewed source.");
        var before = await Fingerprint(connection);
        Check((await Post(client, "historical-jobs/refresh-source", request)).JobId == failed.JobId,
            "A key replay after canonical corrections created a new source request.");
        Check(await Fingerprint(connection) == before, "A failed source request replay changed current or old frozen results.");
    }

    private static async Task VerifyCaptureCommitRecovery(string connection, IServiceProvider services, HttpClient client,
        Control control, HistoricalPlayerDayVerification.Fixture fixture)
    {
        await ChangeAssist(connection, fixture, 4);
        var preview = await Preview(client, fixture);
        var queued = await Post(client, "historical-jobs/refresh-source", Capture(fixture, preview.InputHash!, "production-capture-gap"));
        await Sql(connection, $"UPDATE ml.historical_dataset_jobs SET status='capturing',started_at=now() WHERE job_id={queued.JobId}");
        var frozen = await Call(services, s => s.GetRequiredService<IHistoricalCardSourceService>().CaptureExpectedAsync(2024, preview.InputHash!));
        Check((await Get<HistoricalJobReadInfo>(client, $"historical-jobs/{queued.JobId}")).DatasetId is null,
            "The capture-commit interruption fixture accidentally bound its dataset.");
        var staged = await Call(services, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>()
            .PrepareAsync(frozen.Source.SourceId, fixture.PublicationId, Day(1), Day(7)));
        var other = (await Call(services, s => s.GetRequiredService<IHistoricalReadQueryService>()
            .GetDatasetsAsync(new(2024, "published", 1, 100)))).Items.First(d => d.FromDate == Day(1)
                && d.ToDate == Day(7) && d.SourceHash != preview.InputHash);
        var guarded = await Fingerprint(connection);
        var bind = $"UPDATE ml.historical_dataset_jobs SET source_id={frozen.Source.SourceId},dataset_id={staged.Dataset.DatasetId},status='running' WHERE job_id={queued.JobId}";
        await RejectSql(connection, bind, "A capture request bound its source/dataset without a current capture owner.");
        await RejectSql(connection, $"SELECT set_config('nbm.historical_capture_job_id','{other.PublicationJobId}',true); {bind}",
            "A capture request accepted another job's capture ownership.");
        await RejectSql(connection, $"SELECT set_config('nbm.historical_capture_job_id','{queued.JobId}',true); UPDATE ml.historical_dataset_jobs SET source_id={other.SourceId},dataset_id={other.DatasetId},status='running' WHERE job_id={queued.JobId}",
            "An owning capture job bound a source whose hash differs from its immutable expectation.");
        Check(await Fingerprint(connection) == guarded, "Rejected capture binding changed its staged dataset or queued request.");
        await ChangeAssist(connection, fixture, 5);
        await Call(services, async s => { await s.GetRequiredService<IHistoricalDatasetJobProcessor>().RecoverAsync(CancellationToken.None); return true; });
        var parent = await Get<HistoricalJobReadInfo>(client, $"historical-jobs/{queued.JobId}");
        Check(parent.Status == "interrupted" && parent.SourceId is null && parent.DatasetId is null,
            "Recovery could not stop a captured-but-unbound durable request without inventing a dataset.");
        var retry = await Post(client, $"historical-jobs/{parent.JobId}/retry", new RetryHistoricalDatasetRequest("production-capture-gap-child"));
        control.Enabled = true; var done = await Job(client, retry.JobId, "succeeded"); await control.Pause();
        Check(done.SourceId == frozen.Source.SourceId && done.ExpectedSourceHash == preview.InputHash
            && (await Get<HistoricalDatasetReadInfo>(client, $"historical-datasets/{done.DatasetId}")).SourceHash == preview.InputHash,
            "Retry after capture commit reread changed canonical data instead of reusing its exact sealed expected source.");
        var before = await Fingerprint(connection);
        await RejectSql(connection, $"SELECT set_config('nbm.historical_capture_job_id','{parent.JobId}',true); UPDATE ml.historical_dataset_jobs SET source_id={done.SourceId},dataset_id={done.DatasetId},status='running' WHERE job_id={parent.JobId}",
            "A late interrupted capture parent rebound a dataset after child publication.");
        Check(await Fingerprint(connection) == before, "A rejected stale capture callback modified a published child or parent audit.");
    }

    private static async Task VerifyCaptureCancellation(string connection, HttpClient client, Control control,
        Manifest manifest, HistoricalPlayerDayVerification.Fixture fixture)
    {
        var preview = await Preview(client, fixture);
        var before = await Counts(connection);
        var queued = await Post(client, "historical-jobs/refresh-source", Capture(fixture, preview.InputHash!, "production-capture-cancel"));
        manifest.Hold = true; control.Enabled = true;
        await manifest.Entered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        var cancelling = Post(client, $"historical-jobs/{queued.JobId}/cancel", new { }, HttpStatusCode.OK);
        var response = await cancelling.WaitAsync(TimeSpan.FromSeconds(5));
        Check(response.Status is "cancel_requested" or "cancelled", "Capture cancellation waited for slow source work or lost its cancellation request.");
        var stopped = await Job(client, queued.JobId, "cancelled"); await control.Pause();
        manifest.Release.TrySetResult();
        manifest.Hold = false;
        Check(stopped.DatasetId is null && stopped.SourceId is null && stopped.ExpectedSourceHash == preview.InputHash
            && await Counts(connection) == before,
            "Cancelling in-progress source capture left partial source/numeric data or changed the pinned request.");
    }

    private static async Task VerifyInvalid(HttpClient client, HistoricalPlayerDayVerification.Fixture fixture, HistoricalJobReadInfo published)
    {
        var request = Capture(fixture, new('a', 64), "invalid-source");
        foreach (var invalid in new[] { request with { IdempotencyKey = " " }, request with { IdempotencyKey = new('x', 161) },
            request with { ExpectedSourceHash = "bad" }, request with { ReferencePublicationId = 0 },
            request with { SeasonEndYear = 2027 }, request with { FromDate = Day(5), ToDate = Day(1) } })
            await Error(client, "historical-jobs/refresh-source", invalid, HttpStatusCode.BadRequest);
        await Error(client, "historical-jobs/0/cancel", new { }, HttpStatusCode.BadRequest);
        await Error(client, $"historical-jobs/{published.JobId}/retry", new RetryHistoricalDatasetRequest(" "), HttpStatusCode.BadRequest);
        await Error(client, "historical-jobs/9223372036854775807/retry", new RetryHistoricalDatasetRequest("missing-parent"), HttpStatusCode.NotFound);
    }

    private static async Task VerifyLegacyFrozenRetry(string connection, HttpClient client,
        HistoricalPlayerDayVerification.Fixture fixture, HistoricalJobReadInfo published)
    {
        var parent = (await Get<HistoricalReadPage<HistoricalJobReadInfo>>(client, "historical-jobs?status=cancelled&pageSize=100"))
            .Items.First(j => j.SourceSelectionMode == "capture_expected" && j.ExpectedSourceHash == published.ExpectedSourceHash);
        var guardBefore = await Fingerprint(connection);
        await RejectSql(connection, $"INSERT INTO ml.historical_dataset_jobs(season_end_year,reference_publication_id,profile_id,from_date,to_date,idempotency_key,parent_job_id,source_id,dataset_id) VALUES (2024,{fixture.PublicationId},{published.ProfileId},'2024-01-01','2024-01-07','forged-parent-mode',{parent.JobId},{published.SourceId},{published.DatasetId})",
            "A retry child changed its capture parent's immutable source selection mode/hash.");
        Check(await Fingerprint(connection) == guardBefore, "Rejected parent selection inheritance changed durable request audit.");
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var command = new NpgsqlCommand($"INSERT INTO ml.historical_dataset_jobs(season_end_year,reference_publication_id,profile_id,from_date,to_date,idempotency_key) VALUES (2024,{fixture.PublicationId},{published.ProfileId},'2024-01-01','2024-01-07','legacy-unbound-frozen') RETURNING job_id", c);
        var id = (long)(await command.ExecuteScalarAsync())!;
        var cancelled = await Post(client, $"historical-jobs/{id}/cancel", new { }, HttpStatusCode.OK);
        Check(cancelled.Status == "cancelled" && cancelled.SourceSelectionMode == "frozen" && cancelled.SourceId is null && cancelled.DatasetId is null,
            "Legacy unbound queued frozen jobs could not be cancelled for cleanup.");
        var before = await Fingerprint(connection);
        await Error(client, $"historical-jobs/{id}/retry", new RetryHistoricalDatasetRequest("legacy-invalid-child"), HttpStatusCode.Conflict);
        Check(await Fingerprint(connection) == before, "Retry of an unbound legacy frozen job inserted a poisoned child request.");
    }

    private static async Task VerifyEmptyMigration(string connection)
    {
        await using var db = Context(connection); await db.Database.MigrateAsync();
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        Check(applied.Last() != PreviousMigration, "Historical capture request migration was not installed.");
        await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
        Check((await db.Database.GetAppliedMigrationsAsync()).Last() == PreviousMigration, "Empty capture migration could not be removed.");
        await db.Database.MigrateAsync();
        Check((await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(applied), "Empty capture migration failed its up/down/up roundtrip.");
    }

    private static async Task VerifyPublishedMigrationRefusal(string connection)
    {
        var before = await Fingerprint(connection);
        await using var db = Context(connection); var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var rejected = false;
        try { await db.GetService<IMigrator>().MigrateAsync(PreviousMigration); }
        catch (PostgresException exception) when (exception.SqlState == "23514") { rejected = true; }
        Check(rejected && (await db.Database.GetAppliedMigrationsAsync()).SequenceEqual(applied)
            && await Fingerprint(connection) == before, "Migration downgrade removed capture audit or changed existing rows/history.");
    }

    private static WebApplication App(string connection, Manifest manifest, Control control)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ApplicationName = typeof(PlayerCardsController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection });
        builder.Services.AddApplication(); builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddSingleton<TimeProvider>(new Clock()); builder.Services.AddSingleton<ISeasonCardManifestBuilder>(manifest);
        builder.Services.AddScoped<NbaDbContext>(_ => Context(connection));
        builder.Services.AddScoped<IHistoricalDatasetJobProcessor>(p => new GatedProcessor(ActivatorUtilities.CreateInstance<HistoricalDatasetJobProcessor>(p), control));
        builder.Services.AddSingleton<DailyCardJobWorker>(); builder.Services.AddHostedService(p => p.GetRequiredService<DailyCardJobWorker>());
        builder.Services.AddControllers().AddApplicationPart(typeof(PlayerCardsController).Assembly);
        var app = builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>(); app.MapControllers(); return app;
    }

    private static ServiceProvider Provider(string connection)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddApplication(); services.AddInfrastructure(config);
        services.AddSingleton<TimeProvider>(new Clock()); services.AddScoped<NbaDbContext>(_ => Context(connection)); return services.BuildServiceProvider();
    }
    private static NbaDbContext Context(string connection)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    private static HttpClient Client(WebApplication app) => new()
    { BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()), Timeout = TimeSpan.FromSeconds(20) };
    private static RefreshHistoricalSourceRequest Capture(HistoricalPlayerDayVerification.Fixture f, string hash, string key) =>
        new(2024, f.PublicationId, Day(1), Day(7), hash, key);
    private static Task<HistoricalSourcePreview> Preview(HttpClient client, HistoricalPlayerDayVerification.Fixture fixture) =>
        Get<HistoricalSourcePreview>(client, $"historical-jobs/preview?seasonEndYear=2024&referencePublicationId={fixture.PublicationId}");
    private static async Task<HistoricalJobReadInfo> Job(HttpClient client, long id, string status)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(25);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var job = await Get<HistoricalJobReadInfo>(client, $"historical-jobs/{id}");
            if (job.Status == status) return job;
            if (job.Status is "failed" or "cancelled" or "interrupted" && job.Status != status)
                throw new InvalidOperationException($"Historical job {id} stopped {job.Status} ({job.ErrorCode}) instead of {status}.");
            await Task.Delay(20);
        }
        throw new TimeoutException($"Historical job {id} did not reach {status}.");
    }
    private static async Task<T> Get<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(Root + path);
        if (response.StatusCode != HttpStatusCode.OK) throw new InvalidOperationException($"GET {path}: {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<T>(Json) ?? throw new InvalidOperationException("Null historical response.");
    }
    private static async Task<HistoricalJobReadInfo> Post(HttpClient client, string path, object request, HttpStatusCode expected = HttpStatusCode.Accepted)
    {
        using var response = await client.PostAsJsonAsync(Root + path, request, Json);
        if (response.StatusCode != expected) throw new InvalidOperationException($"POST {path}: {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        Check(response.Headers.CacheControl?.NoStore is true, "Historical mutation response lost its no-store policy.");
        var result = await response.Content.ReadFromJsonAsync<HistoricalJobReadInfo>(Json) ?? throw new InvalidOperationException("Null mutation response.");
        if (expected == HttpStatusCode.Accepted)
            Check(response.Headers.Location?.ToString().EndsWith("/historical-jobs/" + result.JobId, StringComparison.Ordinal) is true,
                "Accepted historical production did not point to its durable GET job resource.");
        return result;
    }
    private static async Task Error(HttpClient client, string path, object request, HttpStatusCode expected)
    {
        using var response = await client.PostAsJsonAsync(Root + path, request, Json);
        Check(response.StatusCode == expected, $"POST {path} returned {response.StatusCode}, expected {expected}.");
        Check(response.Headers.CacheControl?.NoStore is true, "Historical mutation error lost its no-store policy.");
    }
    private static async Task<T> Call<T>(IServiceProvider services, Func<IServiceProvider, Task<T>> action)
    { await using var scope = services.CreateAsyncScope(); return await action(scope.ServiceProvider); }
    private static async Task Wait(Func<bool> condition)
    {
        var until = DateTimeOffset.UtcNow.AddSeconds(20);
        while (!condition()) { if (DateTimeOffset.UtcNow > until) throw new TimeoutException("Shared worker did not become ready."); await Task.Delay(20); }
    }
    private static DateOnly Day(int day) => new(2024, 1, day);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); Interlocked.Increment(ref _checks); }
    private static Task ChangeAssist(string connection, HistoricalPlayerDayVerification.Fixture fixture, int value) =>
        Sql(connection, $"UPDATE nba.player_box_scores SET ast={value} WHERE game_id={fixture.Games[1]} AND player_id={fixture.Known} AND scope_no=1");
    private static async Task Sql(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var command = new NpgsqlCommand(sql, c); await command.ExecuteNonQueryAsync(); }
    private static async Task RejectSql(string connection, string sql, string message)
    {
        var rejected = false;
        try { await Sql(connection, sql); } catch (PostgresException exception) when (exception.SqlState == "23514") { rejected = true; }
        Check(rejected, message);
    }
    private sealed record ProductionCounts(long Snapshots, long Sources, long Datasets, long PlayerDays, long AnnualCards, long Publications);
    private static async Task<ProductionCounts> Counts(string connection)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT (SELECT count(*) FROM ml.card_input_snapshots),(SELECT count(*) FROM ml.historical_card_sources),(SELECT count(*) FROM ml.historical_player_datasets),(SELECT count(*) FROM ml.historical_player_days),(SELECT count(*) FROM ml.player_season_cards),(SELECT count(*) FROM ml.card_publications)", c);
        await using var r = await command.ExecuteReaderAsync(); await r.ReadAsync(); return new(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4), r.GetInt64(5));
    }
    private static async Task<string> Fingerprint(string connection)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        var tables = new List<(string Schema, string Name)>();
        await using (var command = new NpgsqlCommand("SELECT table_schema,table_name FROM information_schema.tables WHERE table_schema IN ('nba','ml') AND table_type='BASE TABLE' ORDER BY table_schema,table_name", c))
        await using (var reader = await command.ExecuteReaderAsync()) while (await reader.ReadAsync()) tables.Add((reader.GetString(0), reader.GetString(1)));
        var parts = new List<string>();
        foreach (var (schema, table) in tables)
        {
            await using var command = new NpgsqlCommand("SELECT count(*)::text||':'||md5(coalesce(string_agg(h,'' ORDER BY h),'')) FROM (SELECT md5(to_jsonb(t)::text) h FROM \"" + schema + "\".\"" + table + "\" t) rows", c);
            parts.Add(schema + '.' + table + ':' + await command.ExecuteScalarAsync());
        }
        return string.Join('|', parts);
    }
    private sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero); }
    private sealed class Manifest(HistoricalPlayerDayVerification.Fixture fixture) : ISeasonCardManifestBuilder
    {
        private readonly HistoricalPlayerDayVerification.Manifest _inner = new(fixture);
        public volatile bool Hold;
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<SeasonCardManifestReport> BuildAsync(int year, CancellationToken token = default)
        {
            if (Hold) { Entered.TrySetResult(); await Release.Task.WaitAsync(token); }
            return await _inner.BuildAsync(year, token);
        }
        public Task<SeasonCardManifestReport> BuildInCurrentTransactionAsync(int year, CancellationToken token = default) => BuildAsync(year, token);
    }
    private sealed class Control
    {
        public volatile bool Enabled;
        public SemaphoreSlim Processing { get; } = new(1);
        public TaskCompletionSource RecoveryEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseRecovery { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task Pause() { Enabled = false; await Processing.WaitAsync(); Processing.Release(); }
    }
    private sealed class GatedProcessor(HistoricalDatasetJobProcessor inner, Control control) : IHistoricalDatasetJobProcessor
    {
        public async Task RecoverAsync(CancellationToken token)
        { control.RecoveryEntered.TrySetResult(); await control.ReleaseRecovery.Task.WaitAsync(token); await inner.RecoverAsync(token); }
        public async Task<long?> ProcessNextAsync(CancellationToken token)
        {
            if (!control.Enabled) return null;
            await control.Processing.WaitAsync(token);
            try { return control.Enabled ? await inner.ProcessNextAsync(token) : null; }
            finally { control.Processing.Release(); }
        }
    }
}

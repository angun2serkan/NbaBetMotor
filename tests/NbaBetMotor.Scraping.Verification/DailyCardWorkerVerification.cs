using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.PlayerCards;
using Npgsql;

/// <summary>Two actual HTTP hosts compete for one real PostgreSQL worker lease in a disposable database.</summary>
internal static class DailyCardWorkerVerification
{
    private const string TestPrefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(TestPrefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Daily worker verification requires an explicitly isolated workflow database.");
        _checks = 0;
        var name = TestPrefix + "workers_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            await using (var db = Context(settings.ConnectionString)) await db.Database.MigrateAsync();
            var players = await SeedAsync(settings.ConnectionString);
            var firstControl = new Control("daily-worker-A");
            var secondControl = new Control("daily-worker-B");
            await using var first = BuildApp(settings.ConnectionString, players, firstControl);
            await using var second = BuildApp(settings.ConnectionString, players, secondControl);
            var annual = await PublishAnnualAsync(first.Services, players);
            try
            {
                await first.StartAsync();
                var firstWorker = first.Services.GetRequiredService<DailyCardJobWorker>();
                await WaitAsync(() => Task.FromResult(firstWorker.IsReady));
                await second.StartAsync();
                var secondWorker = second.Services.GetRequiredService<DailyCardJobWorker>();
                using var firstClient = Client(first);
                using var secondClient = Client(second);
                Check(firstWorker.IsReady && !secondWorker.IsReady && await LeaseCountAsync(settings.ConnectionString) == 1,
                    "Two real API hosts became worker leaders simultaneously or failed to hold exactly one PostgreSQL lease.");
                var initial = await CountsAsync(first.Services);
                using (var options = await secondClient.GetAsync("/api/player-cards/daily-options"))
                    Check(options.StatusCode == HttpStatusCode.OK, "The standby API could not serve read-only daily options.");
                using (var jobs = await secondClient.GetAsync("/api/player-cards/daily-jobs"))
                    Check(jobs.StatusCode == HttpStatusCode.OK, "The standby API could not serve read-only job status.");
                using (var rejected = await secondClient.PostAsJsonAsync("/api/player-cards/daily-jobs",
                    Request(annual.PublicationId, 1, "standby-must-not-start")))
                    Check(rejected.StatusCode == HttpStatusCode.ServiceUnavailable,
                        "The standby API accepted a production request without owning the worker lease.");
                Check(await CountsAsync(first.Services) == initial && initial.States == 0 && initial.Jobs == 0,
                    "Idle workers, standby browsing or rejected production generated daily records.");

                var duplicateStarts = await Task.WhenAll(
                    StartAsync(firstClient, Request(annual.PublicationId, 1, "explicit-worker-job")),
                    StartAsync(firstClient, Request(annual.PublicationId, 1, "explicit-worker-job")));
                var success = duplicateStarts[0];
                Check(duplicateStarts[1].JobId == success.JobId,
                    "Concurrent HTTP submissions with the same idempotency key created different daily jobs.");
                var completed = await WaitForJobAsync(firstClient, success.JobId, "succeeded");
                await WaitAsync(() => Task.FromResult(firstControl.ProcessedJobs.Contains(success.JobId)));
                Check(completed.Days.Single().Status == "succeeded" && completed.Days.Single().PublicationId.HasValue
                    && completed.Days.Single().SucceededPlayers == players.Length && (await CountsAsync(first.Services)).States == players.Length,
                    "An explicit leader API request did not reach one complete durable daily publication.");
                var afterDuplicateStarts = await CountsAsync(first.Services);
                Check(afterDuplicateStarts.Jobs == initial.Jobs + 1 && afterDuplicateStarts.Runs == initial.Runs + 1
                    && afterDuplicateStarts.Publications == initial.Publications + 1 && afterDuplicateStarts.States == players.Length,
                    "Concurrent duplicate HTTP starts produced additional runs, publications or player-state sets.");
                Check(firstControl.ProcessedJobs.Contains(success.JobId) && !secondControl.ProcessedJobs.Contains(success.JobId),
                    "The standby worker processed the leader's job or the real hosted worker was bypassed.");

                firstControl.HoldDate = Day(2);
                var interrupted = await StartAsync(firstClient, Request(annual.PublicationId, 2, "lease-loss-job"));
                var staged = await firstControl.Staged.Task.WaitAsync(TimeSpan.FromSeconds(15));
                Check(staged.JobId == interrupted.JobId && staged.PlayerId == players[0],
                    "The lease-loss fixture did not pause after one committed player under the expected job.");
                var beforeFailure = await GetJobAsync(secondClient, interrupted.JobId);
                Check(beforeFailure.Status == "running" && beforeFailure.Days.Single().Status == "running"
                    && beforeFailure.Days.Single().SucceededPlayers == 1 && beforeFailure.Days.Single().PublicationId is null,
                    "The running leader failed to retain its committed staging result before lease loss.");
                await TerminateLeaseAsync(settings.ConnectionString, firstControl.Name);
                await WaitAsync(() => Task.FromResult(secondWorker.IsReady && !firstWorker.IsReady));
                var recovered = await WaitForJobAsync(secondClient, interrupted.JobId, "interrupted");
                Check(recovered.Days.Single().Status == "interrupted" && recovered.Days.Single().RunId == staged.RunId
                    && secondControl.RecoveryCalls > 0 && await LeaseCountAsync(settings.ConnectionString) == 1,
                    "A real lease disconnect did not promote the standby, recover the exact interrupted run and retain one leader.");
                var oldRun = await WithStore(first.Services, store => store.GetRunAsync(staged.RunId));
                Check(oldRun.Status == "interrupted" && oldRun.Items.Single(item => item.PlayerId == players[0]).DailyStateId == staged.StateId,
                    "Failover discarded committed player success or left the old producer's run active.");
                using (var unavailable = await firstClient.PostAsJsonAsync("/api/player-cards/daily-jobs",
                    Request(annual.PublicationId, 3, "old-leader-must-not-start")))
                    Check(unavailable.StatusCode == HttpStatusCode.ServiceUnavailable,
                        "The former leader API continued to admit work after its PostgreSQL lease connection was terminated.");
                using (var retryResponse = await secondClient.PostAsJsonAsync($"/api/player-cards/daily-jobs/{interrupted.JobId}/retry",
                    new RetryDailyCardJobRequest("failover-user-retry")))
                {
                    Check(retryResponse.StatusCode == HttpStatusCode.Accepted && retryResponse.Headers.Location is not null,
                        "The new leader could not accept an explicit retry after recovering the previous producer.");
                    var retry = (await retryResponse.Content.ReadFromJsonAsync<DailyCardJobInfo>())!;
                    var retried = await WaitForJobAsync(secondClient, retry.JobId, "succeeded");
                    var retriedRun = await WithStore(second.Services, store => store.GetRunAsync(retried.Days.Single().RunId!.Value));
                    Check(retried.ParentJobId == interrupted.JobId && retried.AnnualPublicationId == annual.PublicationId
                        && retried.Days.Single().SnapshotId == staged.SnapshotId
                        && retriedRun.Items.Single(item => item.PlayerId == players[0]).DailyStateId == staged.StateId
                        && (await CountsAsync(second.Services)).States == players.Length * 2,
                        "Failover retry changed exact dependencies, recaptured the frozen day or recalculated committed player success.");
                    var counts = await CountsAsync(second.Services);
                    var head = await WithStore(second.Services, store => store.GetHeadAsync("daily", 2027, current: true));
                    firstControl.Release.TrySetResult();
                    await firstControl.HeldJobFinished.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    var afterOldWorker = await GetJobAsync(secondClient, interrupted.JobId);
                    var afterRun = await WithStore(second.Services, store => store.GetRunAsync(staged.RunId));
                    Check(afterOldWorker.Status == recovered.Status && afterOldWorker.Days.Single().Status == recovered.Days.Single().Status
                        && afterRun.Status == "interrupted" && await CountsAsync(second.Services) == counts,
                        "The delayed former producer overwrote recovered terminal state or produced additional rows after failover.");
                    Check((await WithStore(second.Services, store => store.GetHeadAsync("daily", 2027, current: true)))?.PublicationId == head?.PublicationId
                        && head?.PublicationId == retried.Days.Single().PublicationId && !firstWorker.IsReady && secondWorker.IsReady,
                        "The stale former producer changed the new leader's publication head or regained leadership concurrently.");
                }
            }
            finally
            {
                firstControl.Release.TrySetResult();
                await second.StopAsync();
                await first.StopAsync();
            }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Daily-card worker verification passed: {_checks} isolated checks with two real HTTP hosts, one PostgreSQL leader, standby admission, terminated lease failover and stale-producer isolation.");
    }

    private static WebApplication BuildApp(string connectionString, long[] players, Control control)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(PlayerCardsController).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing"
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        var settings = new NpgsqlConnectionStringBuilder(connectionString) { ApplicationName = control.Name };
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString });
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddApplication();
        builder.Services.AddSingleton<TimeProvider>(new FixedClock());
        builder.Services.AddSingleton<IDailyCardManifestBuilder>(new Manifest(players));
        builder.Services.AddScoped<IDailyStateGenerationService>(services =>
            new ControlledGeneration(services.GetRequiredService<ICardPersistenceStore>(), control));
        builder.Services.AddScoped<IDailyCardJobProcessor>(services =>
            new ObservedProcessor(services.GetRequiredService<DailyCardManagementService>(), control));
        builder.Services.AddSingleton<DailyCardJobWorker>();
        builder.Services.AddHostedService(services => services.GetRequiredService<DailyCardJobWorker>());
        builder.Services.AddControllers().AddApplicationPart(typeof(PlayerCardsController).Assembly);
        var app = builder.Build();
        app.UseMiddleware<ApiExceptionMiddleware>();
        app.MapControllers();
        return app;
    }

    private static HttpClient Client(WebApplication app) => new()
    {
        BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()),
        Timeout = TimeSpan.FromSeconds(20)
    };
    private static StartDailyCardJobRequest Request(long annualId, int day, string key) => new(2027, Day(day), Day(day), annualId, key);
    private static DateOnly Day(int day) => new(2026, 10, day);
    private static async Task<DailyCardJobInfo> StartAsync(HttpClient client, StartDailyCardJobRequest request)
    {
        using var response = await client.PostAsJsonAsync("/api/player-cards/daily-jobs", request);
        Check(response.StatusCode == HttpStatusCode.Accepted && response.Headers.Location is not null,
            "An explicit leader production request did not return HTTP 202 with a durable status location.");
        return (await response.Content.ReadFromJsonAsync<DailyCardJobInfo>())!;
    }
    private static async Task<DailyCardJobInfo> GetJobAsync(HttpClient client, long jobId) =>
        (await client.GetFromJsonAsync<DailyCardJobInfo>($"/api/player-cards/daily-jobs/{jobId}"))!;
    private static async Task<DailyCardJobInfo> WaitForJobAsync(HttpClient client, long jobId, string status)
    {
        DailyCardJobInfo? value = null;
        await WaitAsync(async () => { value = await GetJobAsync(client, jobId); return value.Status == status; });
        return value!;
    }
    private static async Task WaitAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        while (!await condition()) await Task.Delay(25, timeout.Token);
    }
    private static async Task<int> LeaseCountAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("""
            SELECT count(*) FROM pg_locks
            WHERE locktype='advisory' AND granted AND classid=186872682 AND objid=1 AND objsubid=2
              AND database=(SELECT oid FROM pg_database WHERE datname=current_database())
            """, connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
    private static async Task TerminateLeaseAsync(string connectionString, string applicationName)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(TestPrefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Lease termination is restricted to this disposable database.");
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var find = new NpgsqlCommand("""
            SELECT activity.pid FROM pg_locks held JOIN pg_stat_activity activity ON activity.pid=held.pid
            WHERE held.locktype='advisory' AND held.granted AND held.classid=186872682 AND held.objid=1 AND held.objsubid=2
              AND held.database=(SELECT oid FROM pg_database WHERE datname=current_database())
              AND activity.datname=current_database() AND activity.application_name=@application
            """, connection);
        find.Parameters.AddWithValue("application", applicationName);
        var pid = Convert.ToInt32(await find.ExecuteScalarAsync());
        if (pid <= 0 || pid == connection.ProcessID) throw new InvalidOperationException("The controlled worker's unique lease session was not found.");
        await using var terminate = new NpgsqlCommand("SELECT pg_terminate_backend(@pid)", connection);
        terminate.Parameters.AddWithValue("pid", pid);
        Check(await terminate.ExecuteScalarAsync() is true, "The disposable leader lease connection could not be terminated.");
    }
    private static async Task<long[]> SeedAsync(string connectionString)
    {
        await using var db = Context(connectionString);
        db.AddRange(new Season { StartYear = 2025, EndYear = 2026, Label = "Worker annual fixture" },
            new Season { StartYear = 2026, EndYear = 2027, Label = "Worker daily fixture" });
        var players = new[] { new Player { FullName = "Worker Alpha", BrefPlayerId = "workerfixture01" },
            new Player { FullName = "Worker Beta", BrefPlayerId = "workerfixture02" } };
        db.AddRange(players);
        await db.SaveChangesAsync();
        return players.Select(player => player.PlayerId).Order().ToArray();
    }
    private static async Task<CardPublicationInfo> PublishAnnualAsync(IServiceProvider provider, long[] players)
    {
        var snapshot = await WithStore(provider, store => store.CaptureAsync(new("annual", 2026, null, players, [], true,
            "worker-verified-empty-annual-catalogue", true, players, "worker-annual-player-universe-v1")));
        var entries = new List<CardPublicationEntry>();
        foreach (var player in players)
        {
            var card = await WithStore(provider, store => store.CalculateSeasonAsync(snapshot.SnapshotId, player));
            entries.Add(new(player, card.CardId));
        }
        return await WithStore(provider, store => store.PublishAsync(new(snapshot.SnapshotId, entries)));
    }
    private sealed record Counts(int Snapshots, int States, int Jobs, int Runs, int Publications);
    private static async Task<Counts> CountsAsync(IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        return new(await db.CardInputSnapshots.CountAsync(), await db.PlayerDailyStates.CountAsync(), await db.DailyCardJobs.CountAsync(),
            await db.CardGenerationRuns.CountAsync(), await db.CardPublications.CountAsync());
    }
    private static async Task<T> WithStore<T>(IServiceProvider provider, Func<ICardPersistenceStore, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>()); }
    private static NbaDbContext Context(string connectionString)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba")).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        NbaDbContextOptions.AddDomainMappings(options);
        return new(options.Options);
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); Interlocked.Increment(ref _checks); }
    private sealed class FixedClock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 10, 28, 12, 0, 0, TimeSpan.Zero); }
    private sealed class Manifest(long[] players) : IDailyCardManifestBuilder
    {
        public Task<DailyCardManifestReport> BuildAsync(int seasonEndYear, DateOnly asOfDateExclusive,
            long referencePublicationId, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new DailyCardManifestReport(new("daily", seasonEndYear, asOfDateExclusive, players, [],
                SourceCatalogVersion: "worker-empty-prefix-catalogue-v1", QualityAccepted: true,
                ExpectedPlayerIds: players, PlayerUniverseVersion: "worker-daily-player-universe-v1"), 0, players.Length, 0, "{}", 0));
        }
    }
    private sealed record Staging(long JobId, long SnapshotId, long RunId, long StateId, long PlayerId);
    private sealed class Control(string name)
    {
        public string Name { get; } = name;
        public DateOnly? HoldDate { get; set; }
        public TaskCompletionSource<Staging> Staged { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource HeldJobFinished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public System.Collections.Concurrent.ConcurrentBag<long> ProcessedJobs { get; } = [];
        public int RecoveryCalls;
    }
    private sealed class ObservedProcessor(DailyCardManagementService inner, Control control) : IDailyCardJobProcessor
    {
        public async Task RecoverAsync(CancellationToken token)
        { await inner.RecoverAsync(token); Interlocked.Increment(ref control.RecoveryCalls); }
        public async Task<long?> ProcessNextAsync(CancellationToken token)
        {
            var id = await inner.ProcessNextAsync(token);
            if (id.HasValue)
            {
                control.ProcessedJobs.Add(id.Value);
                if (control.Staged.Task.IsCompletedSuccessfully && id == control.Staged.Task.Result.JobId)
                    control.HeldJobFinished.TrySetResult();
            }
            return id;
        }
    }
    private sealed class ControlledGeneration(ICardPersistenceStore store, Control control) : IDailyStateGenerationService
    {
        public async Task<DailyStateGenerationResult> GenerateAsync(DailyStateGenerationRequest request, CancellationToken cancellationToken = default)
        {
            var snapshot = await store.LoadSnapshotAsync(request.SnapshotId, cancellationToken);
            if (control.HoldDate == snapshot.Capture.AsOfDateExclusive)
            {
                var profile = await store.EnsureProfileAsync("daily", cancellationToken);
                var run = await store.CreateRunAsync(new("daily", snapshot.Capture.SeasonEndYear, snapshot.Capture.AsOfDateExclusive,
                    request.SnapshotId, snapshot.Capture.PlayerIds, request.IdempotencyKey,
                    $"daily:{snapshot.Capture.SeasonEndYear}:{snapshot.Capture.AsOfDateExclusive:yyyy-MM-dd}:{profile.ProfileId}:full",
                    ReferencePublicationId: request.ReferencePublicationId, OwningDailyJobId: request.OwningDailyJobId), cancellationToken);
                var player = run.ExpectedPlayerIds[0];
                var annual = await store.GetPublicationAsync(request.ReferencePublicationId, cancellationToken);
                var state = await store.CalculateDailyAsync(request.SnapshotId, player,
                    annual.Items.Single(item => item.PlayerId == player).AnnualCardId, cancellationToken);
                await store.SaveRunItemAsync(run.RunId, player, "succeeded", dailyStateId: state.StateId, cancellationToken: cancellationToken);
                control.Staged.TrySetResult(new(request.OwningDailyJobId!.Value, request.SnapshotId, run.RunId, state.StateId, player));
                // Deliberately delay an old producer even after cancellation; real storage guards must still protect the recovered job.
                await control.Release.Task;
                return await new DailyStateGenerationService(store).GenerateAsync(request, CancellationToken.None);
            }
            return await new DailyStateGenerationService(store).GenerateAsync(request, cancellationToken);
        }
    }
}

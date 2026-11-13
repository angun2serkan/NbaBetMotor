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

/// <summary>Bootstraps annual cards through the actual API/worker without any pre-existing ML data or previous-season reference.</summary>
internal static class AnnualCardManagementVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Annual management verification requires an explicitly isolated workflow database.");
        _checks = 0;
        var database = Prefix + "annual_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin))
            await create.ExecuteNonQueryAsync();
        settings.Database = database;
        try
        {
            await using (var db = Context(settings.ConnectionString)) await db.Database.MigrateAsync();
            var fixture = await SeedAsync(settings.ConnectionString);
            var source = new AnnualSource(fixture);
            var dailySource = new DailySource(fixture.Players);
            var control = new Control();
            await using var app = BuildApp(settings.ConnectionString, source, dailySource, control);
            await VerifyEmptyBootstrapReadOnlyAsync(app.Services, source, fixture);
            await VerifyQueuedOnlyAsync(app.Services);
            CardPublicationInfo firstPublication;
            try
            {
                await app.StartAsync();
                await WaitAsync(() => Task.FromResult(app.Services.GetRequiredService<DailyCardJobWorker>().IsReady));
                using var client = new HttpClient
                {
                    BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()),
                    Timeout = TimeSpan.FromSeconds(20)
                };
                var starts = await Task.WhenAll(StartHttpAsync(client, "bootstrap-first-publication"), StartHttpAsync(client, "bootstrap-first-publication"));
                Check(starts[0].JobId == starts[1].JobId, "Concurrent annual API submissions with one key created multiple jobs.");
                var job = await WaitForJobAsync(app.Services, starts[0].JobId, "succeeded");
                Check(job.PublicationId.HasValue && job.RunId.HasValue && job.SnapshotId.HasValue && job.SucceededPlayers == fixture.Players.Length
                    && job.PlayerCount == fixture.Players.Length && job.GameCount == 1 && job.ReadinessStatus == "ready",
                    "The shared hosted worker failed to produce the first complete annual publication from empty ML storage.");
                firstPublication = await Store(app.Services, service => service.GetPublicationAsync(job.PublicationId!.Value));
                var run = await Store(app.Services, service => service.GetRunAsync(job.RunId!.Value));
                Check(firstPublication.Kind == "annual" && firstPublication.ReferencePublicationId is null
                    && firstPublication.Items.All(item => item.AnnualCardId.HasValue && item.DailyStateId is null)
                    && run.Items.All(item => item.Status == "succeeded" && item.AnnualCardId.HasValue && item.DailyStateId is null),
                    "Initial annual production invented an annual dependency or mixed daily and annual results.");
                var dailyOptions = await Daily(app.Services, service => service.GetOptionsAsync());
                Check(dailyOptions.Seasons.Single(season => season.SeasonEndYear == 2027).ReferencePublications
                        .Any(reference => reference.PublicationId == firstPublication.PublicationId),
                    "The first annual publication did not immediately become a selectable daily reference without a restart.");
                var counts = await CountsAsync(app.Services);
                Check(counts.Cards == fixture.Players.Length && counts.States == 0 && counts.Runs == 1 && counts.Publications == 1,
                    "First annual production duplicated a player-card set or generated daily state data.");
                await VerifyPublishedReadsAsync(app.Services, client, fixture, firstPublication);
            }
            finally { await app.StopAsync(); }

            await VerifyAnnualCancellationAndFrozenRetryAsync(app.Services, source, control, firstPublication);
            await VerifyDailyBusyBlocksAnnualAsync(app.Services, dailySource, firstPublication);
            await VerifyPublicationFailureAndRetryAsync(app.Services, source, control, firstPublication);
            await VerifySourceWaitingAsync(app.Services, source);
            await VerifyPostPublicationCallbackFailureAsync(app.Services, source, control);
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Annual-card management verification passed: {_checks} isolated checks for empty-ML API bootstrap, read-only preview, explicit shared-worker production, cross-kind admission, frozen retry and atomic publication.");
    }

    private static async Task VerifyEmptyBootstrapReadOnlyAsync(IServiceProvider provider, AnnualSource source, Fixture fixture)
    {
        var before = await CountsAsync(provider);
        Check(before == new Counts(0, 0, 0, 0, 0, 0, 0), "Annual bootstrap fixture did not begin with completely empty ML storage.");
        var options = await Annual(provider, service => service.GetOptionsAsync());
        Check(options.CurrentSeasonEndYear == 2027 && options.Seasons.Single(season => season.SeasonEndYear == 2026) is
                { IsPastSeason: true, LatestPublicationId: null, PublishedCardCount: 0 }
            && !options.Seasons.Single(season => season.SeasonEndYear == 2027).IsPastSeason,
            "Annual options depended on an existing publication or failed to distinguish a completed season from the current season.");
        var preview = await Annual(provider, service => service.PreviewAsync(2026));
        Check(preview.CanStart && preview.Status == "ready" && preview.GameCount == 1 && preview.PlayerCount == fixture.Players.Length
            && preview.ExistingPublicationId is null && preview.PostseasonStartsOn.HasValue,
            "A complete first-season source could not be previewed without an older annual reference.");
        var ongoing = await Annual(provider, service => service.PreviewAsync(2027));
        Check(!ongoing.CanStart && ongoing.Status == "waiting_source", "The ongoing season was offered as a completed annual reference.");
        Check((await Annual(provider, service => service.GetJobsAsync())).Count == 0
            && (await Annual(provider, service => service.GetBatchesAsync(2026))).Count == 0,
            "Browsing empty annual storage returned fabricated jobs or publications.");
        source.Missing = true;
        var missing = await Annual(provider, service => service.PreviewAsync(2026));
        Check(!missing.CanStart && missing.Status == "waiting_source" && missing.GameCount is null,
            "A missing annual source catalogue was treated as a valid empty season.");
        source.Missing = false;
        foreach (var request in new StartAnnualCardJobRequest[]
        { new(2027, "current-season"), new(2028, "future-season"), new(1946, "invalid-season"), new(2026, " "), new(2026, new string('x', 161)) })
            await Throws<ArgumentException>(() => Annual(provider, service => service.StartAsync(request)),
                "Annual management accepted a current/future season or an invalid request key.");
        await Throws<ArgumentException>(() => Annual(provider, service => service.GetJobsAsync(101)), "Annual jobs accepted an unbounded list limit.");
        await Throws<ArgumentException>(() => Annual(provider, service => service.GetBatchesAsync(2026, 101)), "Annual batches accepted an unbounded list limit.");
        await Throws<KeyNotFoundException>(() => Annual(provider, service => service.GetJobAsync(long.MaxValue)), "Unknown annual job was accepted.");
        Check(await CountsAsync(provider) == before, "Annual options, preview or rejected requests wrote profiles, snapshots, cards, jobs or publications.");
    }

    private static async Task VerifyQueuedOnlyAsync(IServiceProvider provider)
    {
        var request = new StartAnnualCardJobRequest(2026, "queue-without-production");
        var job = await Annual(provider, service => service.StartAsync(request));
        var counts = await CountsAsync(provider);
        Check(job.Status == "queued" && job.CanCancel && !job.CanRetry && job.SnapshotId is null && job.RunId is null && job.PublicationId is null
            && counts.AnnualJobs == 1 && counts.Profiles == 0 && counts.Snapshots == 0 && counts.Cards == 0 && counts.Runs == 0,
            "Annual queue admission performed capture, calculation or publication before worker execution.");
        var replay = await Annual(provider, service => service.StartAsync(request));
        Check(replay.JobId == job.JobId && await CountsAsync(provider) == counts, "Annual duplicate submission created a second queued job.");
        await Throws<DailyCardJobConflictException>(() => Annual(provider, service => service.StartAsync(new(2026, "different-active-key"))),
            "Annual admission allowed a competing active job.");
        var cancelled = await Annual(provider, service => service.CancelAsync(job.JobId));
        Check(cancelled.Status == "cancelled" && cancelled.CanRetry && !cancelled.CanCancel && cancelled.CompletedAt.HasValue,
            "Queued annual cancellation lost its terminal state or retry availability.");
        var retry = await Annual(provider, service => service.RetryAsync(job.JobId, new("queue-retry")));
        var repeatedRetry = await Annual(provider, service => service.RetryAsync(job.JobId, new("queue-retry")));
        Check(retry.ParentJobId == job.JobId && retry.SeasonEndYear == 2026 && repeatedRetry.JobId == retry.JobId,
            "Annual retry changed season scope or lost its idempotent child-job identity.");
        await Annual(provider, service => service.CancelAsync(retry.JobId));
        Check((await CountsAsync(provider)).Profiles == 0 && (await CountsAsync(provider)).Cards == 0,
            "Queue cancellation/retry generated profiles or annual cards in otherwise empty ML storage.");
    }

    private static async Task VerifyPublishedReadsAsync(IServiceProvider provider, HttpClient client, Fixture fixture, CardPublicationInfo publication)
    {
        using var response = await client.GetAsync("/api/player-cards/annual-batches?seasonEndYear=2026");
        Check(response.StatusCode == HttpStatusCode.OK, "Published annual batch browsing was not exposed by the actual API.");
        var batches = await Annual(provider, service => service.GetBatchesAsync(2026));
        Check(batches.Single() is { IsExactHead: true } && batches.Single().PublicationId == publication.PublicationId
            && batches.Single().PlayerCount == fixture.Players.Length, "Annual batch browsing lost its complete exact-head publication.");
        var first = await Annual(provider, service => service.GetBatchPlayersAsync(publication.PublicationId, 1, 1));
        var second = await Annual(provider, service => service.GetBatchPlayersAsync(publication.PublicationId, 2, 1));
        Check(first.Total == fixture.Players.Length && first.Items.Single().Name == "Annual Alpha"
            && second.Items.Single().Name == "Annual Beta" && first.PublicationId == second.PublicationId,
            "Annual player pagination lost deterministic ordering, total count or its pinned publication.");
        var detail = await Annual(provider, service => service.GetCardAsync(first.Items[0].AnnualCardId));
        Check(detail.PlayerName == first.Items[0].Name && detail.Value.PlayerId == first.Items[0].PlayerId
            && detail.Value.SeasonEndYear == 2026 && detail.Value.IsSeasonClosed && detail.SnapshotId == publication.SnapshotId,
            "Annual detail selected another player's card, season or frozen source.");
        await Throws<ArgumentException>(() => Annual(provider, service => service.GetBatchPlayersAsync(publication.PublicationId, 0, 25)), "Annual pagination accepted page zero.");
        await Throws<ArgumentException>(() => Annual(provider, service => service.GetBatchPlayersAsync(publication.PublicationId, 1, 101)), "Annual pagination accepted oversized pages.");
        await Throws<KeyNotFoundException>(() => Annual(provider, service => service.GetCardAsync(long.MaxValue)), "Unknown annual card was exposed as published.");
        await PlayerCardArchiveVerification.RunAsync(provider, publication.PublicationId);
        await PlayerCardArchiveVerification.HttpAsync(client);
    }

    private static async Task VerifyAnnualCancellationAndFrozenRetryAsync(IServiceProvider provider, AnnualSource source, Control control,
        CardPublicationInfo firstPublication)
    {
        control.HoldBeforeGeneration = true;
        control.Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = await Annual(provider, service => service.StartAsync(new(2026, "cancel-running-annual")));
        var processing = ProcessAnnual(provider);
        var frozen = await control.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var snapshot = await Store(provider, service => service.LoadSnapshotAsync(frozen.SnapshotId));
        var profile = await Store(provider, service => service.EnsureProfileAsync("annual"));
        var beforeInvalidRun = await CountsAsync(provider);
        var ownerBeforeInvalidRun = await Annual(provider, service => service.GetJobAsync(job.JobId));
        await Throws<ArgumentException>(() => Store(provider, service => service.CreateRunAsync(new("annual", 2026, null,
            frozen.SnapshotId, snapshot.Capture.PlayerIds, frozen.IdempotencyKey + ":wrong-owner-key",
            $"annual:2026:{profile.ProfileId}:full", OwningAnnualJobId: job.JobId))),
            "An owning annual job accepted a run key that recovery could not associate with that exact job.");
        Check((await Annual(provider, service => service.GetJobAsync(job.JobId))).RunId == ownerBeforeInvalidRun.RunId
            && await CountsAsync(provider) == beforeInvalidRun
            && (await Store(provider, service => service.GetHeadAsync("annual", 2026)))?.PublicationId == firstPublication.PublicationId,
            "A rejected annual owner key bound a run to the job, left artifacts or changed the published head.");
        await Throws<DailyCardJobConflictException>(() => Daily(provider, service => service.StartAsync(
            new(2027, new(2026, 10, 1), new(2026, 10, 1), firstPublication.PublicationId, "daily-during-annual"))),
            "A daily job bypassed shared admission while an annual job was actively producing cards.");
        await Annual(provider, service => service.CancelAsync(job.JobId));
        await processing.WaitAsync(TimeSpan.FromSeconds(10));
        var cancelled = await Annual(provider, service => service.GetJobAsync(job.JobId));
        Check(cancelled.Status == "cancelled" && cancelled.SnapshotId == frozen.SnapshotId && cancelled.PublicationId is null
            && (await Store(provider, service => service.GetHeadAsync("annual", 2026)))?.PublicationId == firstPublication.PublicationId,
            "Running annual cancellation lost its frozen snapshot or changed the previous full publication.");
        control.HoldBeforeGeneration = false;
        var calls = source.Calls;
        source.Revision++;
        var before = await CountsAsync(provider);
        var retry = await Annual(provider, service => service.RetryAsync(job.JobId, new("annual-cancel-retry")));
        await ProcessAnnual(provider);
        retry = await Annual(provider, service => service.GetJobAsync(retry.JobId));
        Check(retry.Status == "succeeded" && retry.SnapshotId == cancelled.SnapshotId && retry.ParentJobId == job.JobId
            && source.Calls == calls && (await CountsAsync(provider)).Cards == before.Cards,
            "Annual cancellation retry recaptured changed live sources, lost the original scope or duplicated existing cards.");
    }

    private static async Task VerifyDailyBusyBlocksAnnualAsync(IServiceProvider provider, DailySource dailySource, CardPublicationInfo reference)
    {
        dailySource.Hold = true;
        var daily = await Daily(provider, service => service.StartAsync(new(2027, new(2026, 10, 2), new(2026, 10, 2), reference.PublicationId, "busy-daily-job")));
        var processing = ProcessDaily(provider);
        await dailySource.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await Throws<DailyCardJobConflictException>(() => Annual(provider, service => service.StartAsync(new(2026, "annual-during-daily"))),
            "Annual production bypassed shared admission while a daily job was active.");
        await Daily(provider, service => service.CancelAsync(daily.JobId));
        await processing.WaitAsync(TimeSpan.FromSeconds(10));
        Check((await Daily(provider, service => service.GetJobAsync(daily.JobId))).Status == "cancelled"
            && (await CountsAsync(provider)).States == 0, "A cancelled source-waiting daily job generated player states during the annual admission test.");
        dailySource.Hold = false;
    }

    private static async Task VerifyPublicationFailureAndRetryAsync(IServiceProvider provider, AnnualSource source, Control control,
        CardPublicationInfo oldPublication)
    {
        source.Revision++;
        control.FailNextPublication = 1;
        var job = await Annual(provider, service => service.StartAsync(new(2026, "annual-publication-failure")));
        await ProcessAnnual(provider);
        var failed = await Annual(provider, service => service.GetJobAsync(job.JobId));
        Check(failed.CanRetry && failed.Status != "succeeded" && failed.RunId.HasValue && failed.SucceededPlayers == 2 && failed.PublicationId is null
            && (await Store(provider, service => service.GetHeadAsync("annual", 2026)))?.PublicationId == oldPublication.PublicationId,
            "Annual publication failure discarded successful staging results or replaced the previous head.");
        var failedRun = await Store(provider, service => service.GetRunAsync(failed.RunId!.Value));
        Check(failedRun.Status == "succeeded" && failedRun.Items.All(item => item.Status == "succeeded"),
            "Annual publication failure rewrote the completed calculation run.");
        await Throws<KeyNotFoundException>(() => Annual(provider, service => service.GetCardAsync(failedRun.Items[0].AnnualCardId!.Value)),
            "An unpublished annual staging card was exposed as a published UI result.");
        var before = await CountsAsync(provider);
        var calls = source.Calls;
        source.Revision++;
        var retry = await Annual(provider, service => service.RetryAsync(failed.JobId, new("annual-publication-retry")));
        await ProcessAnnual(provider);
        var completed = await Annual(provider, service => service.GetJobAsync(retry.JobId));
        Check(completed.Status == "succeeded" && completed.SnapshotId == failed.SnapshotId && source.Calls == calls
            && completed.PublicationId.HasValue && completed.PublicationId != oldPublication.PublicationId
            && (await CountsAsync(provider)).Cards == before.Cards
            && (await Store(provider, service => service.GetHeadAsync("annual", 2026)))?.PublicationId == completed.PublicationId,
            "Annual publication retry failed to reuse its frozen successful cards or failed its explicit head correction.");
        Check((await Store(provider, service => service.GetPublicationAsync(oldPublication.PublicationId))).ManifestHash == oldPublication.ManifestHash,
            "A corrected annual publication mutated the original historical manifest.");
    }

    private static async Task VerifySourceWaitingAsync(IServiceProvider provider, AnnualSource source)
    {
        source.Missing = true;
        var before = await CountsAsync(provider);
        var job = await Annual(provider, service => service.StartAsync(new(2026, "annual-source-not-ready")));
        await ProcessAnnual(provider);
        var waiting = await Annual(provider, service => service.GetJobAsync(job.JobId));
        Check(waiting.Status == "failed" && waiting.ReadinessStatus == "waiting_source" && waiting.CanRetry && waiting.SnapshotId is null
            && waiting.ErrorCode == "annual_source_catalogue_missing" && (await CountsAsync(provider)).Cards == before.Cards,
            "A missing annual catalogue lost its actionable source-waiting result or generated cards.");
        source.Missing = false;
    }

    private static async Task VerifyPostPublicationCallbackFailureAsync(IServiceProvider provider, AnnualSource source, Control control)
    {
        source.Revision++;
        control.ThrowAfterPublication = true;
        var job = await Annual(provider, service => service.StartAsync(new(2026, "annual-after-publish-throw")));
        await ProcessAnnual(provider);
        var completed = await Annual(provider, service => service.GetJobAsync(job.JobId));
        Check(completed.Status == "succeeded" && !completed.CanRetry && completed.PublicationId.HasValue && completed.RunId.HasValue
            && completed.CompletedAt.HasValue && completed.ErrorCode is null
            && (await Store(provider, service => service.GetHeadAsync("annual", 2026)))?.PublicationId == completed.PublicationId,
            "A callback failure after annual publication commit erased atomic job/run/publication success.");
        control.ThrowAfterPublication = false;
    }

    private static WebApplication BuildApp(string connectionString, AnnualSource source, DailySource dailySource, Control control)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ApplicationName = typeof(PlayerCardsController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connectionString });
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddApplication();
        builder.Services.AddSingleton<TimeProvider>(new Clock());
        builder.Services.AddSingleton<ISeasonCardManifestBuilder>(source);
        builder.Services.AddSingleton<IDailyCardManifestBuilder>(dailySource);
        builder.Services.AddScoped<CardPersistenceStore>();
        builder.Services.AddScoped<ICardPersistenceStore>(services => new PublicationProbe(services.GetRequiredService<CardPersistenceStore>(), control));
        builder.Services.AddScoped<ISeasonCardGenerationService>(services => new ControlledGeneration(
            services.GetRequiredService<ICardPersistenceStore>(), services.GetRequiredService<ISeasonCardGenerationLease>(),
            services.GetRequiredService<TimeProvider>(), control));
        builder.Services.AddSingleton<DailyCardJobWorker>();
        builder.Services.AddHostedService(services => services.GetRequiredService<DailyCardJobWorker>());
        builder.Services.AddControllers().AddApplicationPart(typeof(PlayerCardsController).Assembly);
        var app = builder.Build();
        app.UseMiddleware<ApiExceptionMiddleware>();
        app.MapControllers();
        return app;
    }
    private static async Task<AnnualCardJobInfo> StartHttpAsync(HttpClient client, string key)
    {
        using var response = await client.PostAsJsonAsync("/api/player-cards/annual-jobs", new StartAnnualCardJobRequest(2026, key));
        Check(response.StatusCode == HttpStatusCode.Accepted && response.Headers.Location is not null,
            "First annual generation through the API did not return HTTP 202 and a durable status location.");
        return (await response.Content.ReadFromJsonAsync<AnnualCardJobInfo>())!;
    }
    private static async Task<AnnualCardJobInfo> WaitForJobAsync(IServiceProvider provider, long id, string status)
    {
        AnnualCardJobInfo? result = null;
        await WaitAsync(async () => { result = await Annual(provider, service => service.GetJobAsync(id)); return result.Status == status; });
        return result!;
    }
    private static async Task WaitAsync(Func<Task<bool>> predicate)
    { using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)); while (!await predicate()) await Task.Delay(25, timeout.Token); }
    private static async Task<T> Annual<T>(IServiceProvider provider, Func<IAnnualCardManagementService, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<IAnnualCardManagementService>()); }
    private static async Task<T> Daily<T>(IServiceProvider provider, Func<IDailyCardManagementService, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<IDailyCardManagementService>()); }
    private static async Task<T> Store<T>(IServiceProvider provider, Func<ICardPersistenceStore, Task<T>> action)
    { await using var scope = provider.CreateAsyncScope(); return await action(scope.ServiceProvider.GetRequiredService<ICardPersistenceStore>()); }
    private static async Task<long?> ProcessAnnual(IServiceProvider provider)
    { await using var scope = provider.CreateAsyncScope(); return await scope.ServiceProvider.GetRequiredService<IAnnualCardJobProcessor>().ProcessNextAsync(CancellationToken.None); }
    private static async Task<long?> ProcessDaily(IServiceProvider provider)
    { await using var scope = provider.CreateAsyncScope(); return await scope.ServiceProvider.GetRequiredService<IDailyCardJobProcessor>().ProcessNextAsync(CancellationToken.None); }
    private sealed record Counts(int Profiles, int Snapshots, int Cards, int States, int AnnualJobs, int Runs, int Publications);
    private static async Task<Counts> CountsAsync(IServiceProvider provider)
    {
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        return new(await db.CardProfiles.CountAsync(), await db.CardInputSnapshots.CountAsync(), await db.PlayerSeasonCards.CountAsync(),
            await db.PlayerDailyStates.CountAsync(), await db.AnnualCardJobs.CountAsync(), await db.CardGenerationRuns.CountAsync(), await db.CardPublications.CountAsync());
    }
    private static NbaDbContext Context(string connectionString)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba")).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    private static async Task<Fixture> SeedAsync(string connectionString)
    {
        await using var db = Context(connectionString);
        var annual = new Season { StartYear = 2025, EndYear = 2026, Label = "Annual bootstrap source" };
        var target = new Season { StartYear = 2026, EndYear = 2027, Label = "Annual bootstrap next season" };
        var franchise = new Franchise { Name = "Annual bootstrap home" };
        var away = new Franchise { Name = "Annual bootstrap away" };
        var players = new[] { new Player { FullName = "Annual Alpha", BrefPlayerId = "annualui01" }, new Player { FullName = "Annual Beta", BrefPlayerId = "annualui02" } };
        db.AddRange(annual, target, franchise, away); db.AddRange(players); await db.SaveChangesAsync();
        var homeTeam = new TeamSeason { SeasonId = annual.SeasonId, FranchiseId = franchise.FranchiseId, BrefCode = "AUH", Name = franchise.Name };
        var awayTeam = new TeamSeason { SeasonId = annual.SeasonId, FranchiseId = away.FranchiseId, BrefCode = "AUA", Name = away.Name };
        var game = new Game { SeasonId = annual.SeasonId, GameDate = new(2026, 1, 1), Status = "final", GameType = "regular_season", CountsTowardRegularSeason = true };
        db.AddRange(homeTeam, awayTeam, game); await db.SaveChangesAsync();
        db.AddRange(new GameTeam { GameId = game.GameId, SeasonId = annual.SeasonId, TeamSeasonId = homeTeam.TeamSeasonId, Side = "home" },
            new GameTeam { GameId = game.GameId, SeasonId = annual.SeasonId, TeamSeasonId = awayTeam.TeamSeasonId, Side = "away" });
        for (short scope = 0; scope <= 4; scope++) db.Add(new GameScope { GameId = game.GameId, ScopeNo = scope, DurationSeconds = scope == 0 ? 2880 : 720 });
        await db.SaveChangesAsync();
        db.AddRange(new GamePlayer { GameId = game.GameId, PlayerId = players[0].PlayerId, TeamSeasonId = homeTeam.TeamSeasonId, ParticipationStatus = "played" },
            new GamePlayer { GameId = game.GameId, PlayerId = players[1].PlayerId, TeamSeasonId = awayTeam.TeamSeasonId, ParticipationStatus = "played" });
        await db.SaveChangesAsync();
        return new(game.GameId, players.Select(player => player.PlayerId).Order().ToArray());
    }
    private sealed record Fixture(long GameId, long[] Players);
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); Interlocked.Increment(ref _checks); }
    private static async Task Throws<T>(Func<Task> action, string message) where T : Exception
    { try { await action(); } catch (T) { Interlocked.Increment(ref _checks); return; } throw new InvalidOperationException(message); }
    private sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 10, 28, 12, 0, 0, TimeSpan.Zero); }
    private sealed class AnnualSource(Fixture fixture) : ISeasonCardManifestBuilder
    {
        public int Calls;
        public int Revision = 1;
        public bool Missing;
        public Task<SeasonCardManifestReport> BuildAsync(int seasonEndYear, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); Interlocked.Increment(ref Calls);
            if (Missing) throw new SeasonCardSourceNotReadyException("annual_source_catalogue_missing", "Controlled missing source catalogue.");
            var request = new CardInputReadRequest("annual", seasonEndYear, null, fixture.Players, [fixture.GameId], true,
                "annual-ui-source-revision-" + Revision, true, fixture.Players, "annual-ui-universe-v1",
                "{\"fixture\":\"one independently verified completed season game\"}", "exclude_pending_reviews_v1");
            return Task.FromResult(new SeasonCardManifestReport(request, 1, fixture.Players.Length, new(2026, 4, 14), 1, "{}"));
        }
    }
    private sealed class DailySource(long[] players) : IDailyCardManifestBuilder
    {
        public bool Hold;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task<DailyCardManifestReport> BuildAsync(int year, DateOnly date, long reference, CancellationToken cancellationToken = default)
        {
            if (Hold) { Started.TrySetResult(); await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
            return new(new("daily", year, date, players, [], SourceCatalogVersion: "annual-ui-empty-daily-prefix", QualityAccepted: true,
                ExpectedPlayerIds: players, PlayerUniverseVersion: "annual-ui-daily-universe-v1"), 0, players.Length, 0, "{}", 0);
        }
    }
    private sealed class Control
    {
        public bool HoldBeforeGeneration;
        public bool ThrowAfterPublication;
        public int FailNextPublication;
        public TaskCompletionSource<SeasonCardGenerationRequest> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private sealed class ControlledGeneration(ICardPersistenceStore store, ISeasonCardGenerationLease lease, TimeProvider clock, Control control)
        : ISeasonCardGenerationService
    {
        public async Task<SeasonCardGenerationResult> GenerateAsync(SeasonCardGenerationRequest request, CancellationToken cancellationToken = default)
        {
            if (control.HoldBeforeGeneration) { control.Started.TrySetResult(request); await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken); }
            var result = await new SeasonCardGenerationService(store, lease, clock).GenerateAsync(request, cancellationToken);
            if (control.ThrowAfterPublication && result.PublicationStatus == "published") throw new IOException("Controlled lost acknowledgement after annual publication committed.");
            return result;
        }
    }
    private sealed class PublicationProbe(ICardPersistenceStore inner, Control control) : ICardPersistenceStore
    {
        public Task<CardProfileInfo> EnsureProfileAsync(string kind, CancellationToken cancellationToken = default) => inner.EnsureProfileAsync(kind, cancellationToken);
        public Task<StoredCardSnapshot> CaptureAsync(CardInputReadRequest request, CancellationToken cancellationToken = default) => inner.CaptureAsync(request, cancellationToken);
        public Task<StoredCardSnapshot> LoadSnapshotAsync(long id, CancellationToken cancellationToken = default) => inner.LoadSnapshotAsync(id, cancellationToken);
        public Task<StoredSeasonCard> CalculateSeasonAsync(long id, long player, CancellationToken cancellationToken = default) => inner.CalculateSeasonAsync(id, player, cancellationToken);
        public Task<StoredDailyState> CalculateDailyAsync(long id, long player, long? annualCardId = null, CancellationToken cancellationToken = default) => inner.CalculateDailyAsync(id, player, annualCardId, cancellationToken);
        public Task<StoredSeasonCard> GetSeasonAsync(long id, CancellationToken cancellationToken = default) => inner.GetSeasonAsync(id, cancellationToken);
        public Task<StoredDailyState> GetDailyAsync(long id, CancellationToken cancellationToken = default) => inner.GetDailyAsync(id, cancellationToken);
        public Task<CardRunInfo> CreateRunAsync(CardRunRequest request, CancellationToken cancellationToken = default) => inner.CreateRunAsync(request, cancellationToken);
        public Task<CardRunInfo> GetRunAsync(long id, CancellationToken cancellationToken = default) => inner.GetRunAsync(id, cancellationToken);
        public Task SaveRunItemAsync(long id, long player, string status, long? annualCardId = null, long? dailyStateId = null,
            string? errorCode = null, CancellationToken cancellationToken = default) => inner.SaveRunItemAsync(id, player, status, annualCardId, dailyStateId, errorCode, cancellationToken);
        public Task<CardRunInfo> CompleteRunAsync(long id, CancellationToken cancellationToken = default) => inner.CompleteRunAsync(id, cancellationToken);
        public Task<CardPublicationInfo> PublishAsync(CardPublicationRequest request, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref control.FailNextPublication, 0) == 1) throw new TimeoutException("Controlled publication storage failure.");
            return inner.PublishAsync(request, cancellationToken);
        }
        public Task<CardPublicationInfo> GetPublicationAsync(long id, CancellationToken cancellationToken = default) => inner.GetPublicationAsync(id, cancellationToken);
        public Task<CardPublicationInfo?> GetHeadAsync(string kind, int year, DateOnly? asOfDateExclusive = null, bool current = false,
            string publicationScope = "full", CancellationToken cancellationToken = default) => inner.GetHeadAsync(kind, year, asOfDateExclusive, current, publicationScope, cancellationToken);
    }
}

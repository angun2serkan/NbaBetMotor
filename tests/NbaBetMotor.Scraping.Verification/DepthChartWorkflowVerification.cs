using System.Net;
using System.Net.Http.Json;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.DepthCharts;
using NbaBetMotor.Infrastructure.Scraping.Parsing;
using Npgsql;

internal static class DepthChartWorkflowVerification
{
    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith("nba_scrape_workflow_test_") != true)
            throw new InvalidOperationException("Depth-chart verification requires an isolated database.");
        var name = "nba_scrape_workflow_test_depth_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            await using (var db = Context(settings.ConnectionString))
            {
                await db.Database.MigrateAsync();
                var state = new State();
                await SeedAsync(db, state);
                await VerifyWorkflowAsync(db, state);
            }
            await VerifyApiAsync(settings.ConnectionString);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin);
            await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine("Depth chart persistence/workflow/API verification passed: complete discovery, atomic rollback, A-B-A, coverage, retries, cancellation, restart and shared job lock.");
    }

    private static NbaDbContext Context(string connection)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"))
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        NbaDbContextOptions.AddDomainMappings(options);
        return new(options.Options);
    }
    private static DepthChartService Service(NbaDbContext db, State state) =>
        new(db, new Source(db, state), new Catalog(state), new Chart(), TimeProvider.System);

    private static async Task SeedAsync(NbaDbContext db, State state)
    {
        var old = new Season { StartYear = 2025, EndYear = 2026, Label = "2025-26" };
        var current = new Season { StartYear = 2026, EndYear = 2027, Label = "2026-27" };
        db.AddRange(old, current);
        await db.SaveChangesAsync();
        foreach (var item in state.Teams)
        {
            var franchise = new Franchise { Name = item.Name };
            db.Franchises.Add(franchise); await db.SaveChangesAsync();
            db.TeamSeasons.Add(new TeamSeason { SeasonId = old.SeasonId, FranchiseId = franchise.FranchiseId,
                BrefCode = item.BrefCode, Name = item.Name });
            if (item.BrefCode == "BOS") db.TeamSeasons.Add(new TeamSeason { SeasonId = current.SeasonId,
                FranchiseId = franchise.FranchiseId, BrefCode = item.BrefCode, Name = item.Name });
        }
        db.Players.Add(new Player { BrefPlayerId = "wfplayer01", FullName = "Canonical profile", HeightCm = 201m, Shoots = "left" });
        var run = new ScrapeRun { Mode = "manual", ParserVersion = "seed", Status = "succeeded" };
        var game = new Game { SeasonId = current.SeasonId, GameDate = new DateOnly(2026, 10, 20), GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true };
        db.AddRange(run, game); await db.SaveChangesAsync();
        var snapshot = new SourceSnapshot { RunId = run.RunId, Url = "https://www.basketball-reference.com/seed", ParserVersion = "seed" };
        db.SourceSnapshots.Add(snapshot); await db.SaveChangesAsync();
        var team = await db.TeamSeasons.SingleAsync(t => t.SeasonId == current.SeasonId);
        db.GameScopes.Add(new GameScope { GameId = game.GameId, ScopeNo = 0 });
        db.GameTeams.Add(new GameTeam { GameId = game.GameId, SeasonId = current.SeasonId, TeamSeasonId = team.TeamSeasonId, Side = "home" });
        await db.SaveChangesAsync();
        db.TeamBoxScores.Add(new TeamBoxScore { GameId = game.GameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = 0, SourceSnapshotId = snapshot.SnapshotId });
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
    }

    private static async Task VerifyWorkflowAsync(NbaDbContext db, State state)
    {
        var service = Service(db, state);
        var coverage = (await service.GetCoverageAsync()).Single();
        Check(coverage.BoxScoreTeamCount == 1 && coverage.KnownTeamCount == 1 && coverage.ExpectedTeamCount is null,
            "Known teams were mistaken for a complete season catalog.");
        await RejectAsync(() => service.StartAsync(new([2026])), "Season without box scores was accepted.");
        state.CatalogIdentityFails = true;
        var identityFailure = await ExecuteAsync(service, new([2027]));
        Check((await service.GetRunAsync(identityFailure))!.Progress.KnownTargets == 0
            && (await service.GetCoverageAsync()).Single().KnownTeamCount == 1,
            "Ambiguous franchise discovery published new teams or a partial target set.");
        state.CatalogIdentityFails = false;
        var first = await ExecuteAsync(service, new([2027]));
        coverage = (await service.GetCoverageAsync()).Single();
        Check(coverage.ExpectedTeamCount == 30 && coverage.KnownTeamCount == 30 && coverage.ChartCount == 30,
            "Discovery failed to create all 29 teams without box scores.");
        var teams = await service.GetTeamsAsync(2027, null, null, 1, 100);
        var bos = teams.Items.Single(t => t.BrefCode == "BOS");
        var chi = teams.Items.Single(t => t.BrefCode == "CHI");
        var original = bos.CurrentVersionId!.Value;
        Check((await service.GetChartAsync(chi.TeamSeasonId))!.Entries.Count == 0, "A valid empty chart was not published.");
        Check((await db.Players.AsNoTracking().SingleAsync(p => p.BrefPlayerId == "wfplayer01")) is { FullName: "Canonical profile", HeightCm: 201m, Shoots: "left" },
            "A chart overwrote a canonical player profile.");
        var chartCalls = state.ChartCalls;
        var skip = await ExecuteAsync(service, new([2027]));
        Check(state.ChartCalls == chartCalls && (await service.GetRunAsync(skip))!.Progress.SkippedTargets == 30,
            "A missing-only run downloaded saved current-parser charts.");
        var unchanged = await ExecuteAsync(service, new([2027], true));
        Check((await service.GetRunAsync(unchanged))!.Progress.UnchangedTargets == 30 && await db.TeamDepthChartVersions.CountAsync() == 30,
            "An unchanged HTTP refresh duplicated immutable versions.");
        state.Bodies["BOS"] = "B";
        await ExecuteAsync(service, new([2027], true));
        Check((await service.GetChartAsync(bos.TeamSeasonId))!.Version.VersionId != original, "Changed content was not published.");
        state.Bodies["BOS"] = "A";
        await ExecuteAsync(service, new([2027], true));
        Check((await service.GetChartAsync(bos.TeamSeasonId))!.Version.VersionId == original && await db.TeamDepthChartVersions.CountAsync() == 31,
            "A-B-A failed to reuse A or selected MAX(version_id) as current.");
        state.Statuses["BOS"] = 404;
        var failure = await ExecuteAsync(service, new([2027], true));
        var failureRun = (await service.GetRunAsync(failure))!;
        Check(failureRun.Status == "partial" && failureRun.Progress.FailedTargets == 1
            && (await service.GetChartAsync(bos.TeamSeasonId))!.Version.VersionId == original,
            "Source unavailable replaced a successful chart or lost partial status.");
        state.Statuses.Clear();
        await RejectAsync(() => service.CreateRetryAsync(failure, new(chi.TeamSeasonId)), "A saved chart was accepted as a retry.");
        var retry = await service.CreateRetryAsync(failure, new(bos.TeamSeasonId));
        await service.ExecuteAsync(retry); await service.CompleteAsync(retry);
        var retryRun = (await service.GetRunAsync(retry))!;
        Check(retryRun.Progress.TotalTargets == 1 && retryRun.Seasons.Single().DiscoveryStatus == "reused"
            && retryRun.Seasons.Single().CatalogSourceRunId is not null
            && (await service.GetCoverageAsync()).Single().ExpectedTeamCount == 30,
            "Retry subset replaced the complete catalog denominator.");
        state.CatalogFails = true;
        var discoveryFailure = await ExecuteAsync(service, new([2027]));
        Check((await service.GetRunAsync(discoveryFailure)) is { Status: "failed", Progress.KnownTargets: 0 }
            && (await service.GetCoverageAsync()).Single() is { ExpectedTeamCount: 30, LastDiscovery.DiscoveryStatus: "failed" },
            "Failed discovery published a partial target list or removed its prior complete catalog.");
        state.CatalogFails = false;
        var discoveryRetry = await service.CreateRetryAsync(discoveryFailure, new(SeasonEndYear: 2027));
        await service.ExecuteAsync(discoveryRetry); await service.CompleteAsync(discoveryRetry);
        Check((await service.GetRunAsync(discoveryRetry))!.Progress.TotalTargets == 30, "Discovery retry did not rediscover the full season.");

        // Force a database failure after player and version inserts, before pointer/target publication.
        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION nba.reject_depth_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN IF NEW.source_stats_raw='rollback-sentinel' THEN RAISE EXCEPTION 'fixture rollback'; END IF; RETURN NEW; END; $$;
            CREATE TRIGGER depth_fixture BEFORE INSERT ON nba.team_depth_chart_entries FOR EACH ROW EXECUTE FUNCTION nba.reject_depth_fixture();
            """);
        var beforeVersions = await db.TeamDepthChartVersions.CountAsync();
        state.Bodies["BOS"] = "rollback";
        var rollback = await ExecuteAsync(service, new([2027], true));
        Check((await service.GetRunAsync(rollback))!.Status == "partial"
            && await db.TeamDepthChartVersions.CountAsync() == beforeVersions
            && !await db.Players.AnyAsync(p => p.BrefPlayerId == "rollback01")
            && (await service.GetChartAsync(bos.TeamSeasonId))!.Version.VersionId == original,
            "Importer failure committed a player, version, entries, or pointer partially.");
        var failedRow = (await service.GetRunTeamsAsync(rollback, "unsaved", 1, 100))!.Items.Single();
        Check(failedRow.Attempt.SourceSnapshotId is not null, "Rollback discarded the failed source evidence.");
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER depth_fixture ON nba.team_depth_chart_entries; DROP FUNCTION nba.reject_depth_fixture();");
        state.Bodies["BOS"] = "A";
        state.Errors["BOS"] = "partial HTTP 200 response";
        var partialHttp = await ExecuteAsync(service, new([2027], true));
        Check((await service.GetRunAsync(partialHttp))!.Progress.FailedTargets == 1, "HTTP 200 with transport error was published.");
        state.Errors.Clear();

        var cancel = await service.StartAsync(new([2027]));
        await service.CompleteAsync(cancel, "Scrape cancelled.");
        Check((await service.GetRunAsync(cancel)) is { Status: "failed", Seasons: [{ DiscoveryStatus: "cancelled" }] },
            "Cancellation before discovery lost its requested season or failed status.");
        var cancelledAfterSuccess = await service.StartAsync(new([2027]));
        await service.ExecuteAsync(cancelledAfterSuccess);
        await service.CompleteAsync(cancelledAfterSuccess, "Scrape cancelled.");
        Check((await service.GetRunAsync(cancelledAfterSuccess)) is { Status: "failed", Progress.SkippedTargets: 30 },
            "Cancellation with successful targets was incorrectly marked partial or successful.");
        var interrupted = await service.StartAsync(new([2027]));
        await service.CompleteAsync(interrupted, "Backend restart.", interrupted: true);
        Check((await service.GetRunAsync(interrupted))!.Seasons.Single().DiscoveryStatus == "interrupted", "Restart did not interrupt unfinished discovery.");
        Check(await service.GetChartAsync(chi.TeamSeasonId, original) is null, "A version from another team was accepted.");
        await RejectAsync(() => service.GetTeamsAsync(2027, null, null, 1, 101), "Unbounded team page was accepted.");

        // A successful season plus a failed second discovery must be partial, even with no failed chart target.
        var prior = await db.Seasons.SingleAsync(s => s.EndYear == 2026);
        var seedScore = await db.TeamBoxScores.IgnoreQueryFilters().SingleAsync();
        var seedGame = await db.Games.SingleAsync(g => g.GameId == seedScore.GameId);
        var priorTeam = await db.TeamSeasons.SingleAsync(t => t.SeasonId == prior.SeasonId && t.BrefCode == "BOS");
        var priorGame = new Game { SeasonId = prior.SeasonId, GameDate = new DateOnly(2026, 1, 1), GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true };
        db.Games.Add(priorGame); await db.SaveChangesAsync();
        db.GameScopes.Add(new GameScope { GameId = priorGame.GameId, ScopeNo = 0 });
        db.GameTeams.Add(new GameTeam { GameId = priorGame.GameId, SeasonId = prior.SeasonId, TeamSeasonId = priorTeam.TeamSeasonId, Side = "home" });
        await db.SaveChangesAsync();
        db.TeamBoxScores.Add(new TeamBoxScore { GameId = priorGame.GameId, TeamSeasonId = priorTeam.TeamSeasonId, ScopeNo = 0, SourceSnapshotId = seedScore.SourceSnapshotId });
        await db.SaveChangesAsync();
        state.FailedCatalogYear = 2026;
        var mixed = await ExecuteAsync(service, new([2026, 2027]));
        var mixedRun = (await service.GetRunAsync(mixed))!;
        Check(mixedRun.Status == "partial" && mixedRun.Progress.FailedDiscoverySeasons == 1 && mixedRun.Progress.FailedTargets == 0,
            "Failed season discovery was ignored because every known chart succeeded.");
    }

    private static async Task<long> ExecuteAsync(DepthChartService service, StartDepthChartRequest request)
    { var id = await service.StartAsync(request); await service.ExecuteAsync(id); await service.CompleteAsync(id); return id; }

    private static async Task VerifyApiAsync(string connection)
    {
        var state = new State { Hold = true };
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ApplicationName = typeof(DepthChartsController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection });
        builder.Services.AddInfrastructure(builder.Configuration); builder.Services.AddApplication();
        builder.Services.AddDbContext<NbaDbContext>((_, options) => options.AddInterceptors(new CompletionInterceptor(state)));
        builder.Services.AddSingleton(state);
        builder.Services.AddScoped<ISourceDocumentService>(sp => new Source(sp.GetRequiredService<NbaDbContext>(), state));
        builder.Services.AddSingleton<ITeamCatalogHtmlParser>(new Catalog(state));
        builder.Services.AddSingleton<IDepthChartHtmlParser>(new Chart());
        builder.Services.AddSingleton<ScrapeJobCoordinator>();
        builder.Services.AddSingleton<IDepthChartJobRunner>(sp => sp.GetRequiredService<ScrapeJobCoordinator>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<ScrapeJobCoordinator>());
        builder.Services.AddControllers().AddApplicationPart(typeof(DepthChartsController).Assembly);
        await using var app = builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>(); app.MapControllers();
        long stale;
        await using (var scope = app.Services.CreateAsyncScope()) stale = await scope.ServiceProvider.GetRequiredService<IDepthChartService>().StartAsync(new([2027]));
        await app.StartAsync();
        var coordinator = app.Services.GetRequiredService<ScrapeJobCoordinator>();
        await WaitAsync(() => Task.FromResult(coordinator.IsReady));
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(15) };
        Check((await client.GetFromJsonAsync<DepthChartRunResponse>($"/api/depth-charts/runs/{stale}"))!.Seasons.Single().DiscoveryStatus == "interrupted",
            "API startup failed to recover a stale depth discovery.");
        using (var wrongFamily = await client.GetAsync($"/api/scraping/runs/{stale}")) Check(wrongFamily.StatusCode == HttpStatusCode.NotFound, "Depth run leaked into the box-score API.");
        using (var invalid = await client.PostAsJsonAsync("/api/depth-charts/runs", new { seasonEndYears = new[] { 1999 } }))
            Check(invalid.StatusCode == HttpStatusCode.BadRequest, "API accepted an ineligible season.");
        using var start = await client.PostAsJsonAsync("/api/depth-charts/runs", new { seasonEndYears = new[] { 2027 }, forceRefresh = true });
        Check(start.StatusCode == HttpStatusCode.Accepted && start.Headers.Location is not null, "Depth start did not return 202 with Location.");
        var id = (await start.Content.ReadFromJsonAsync<DepthChartAcceptedResponse>())!.RunId;
        await state.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        using (var competing = await client.PostAsJsonAsync("/api/scraping/runs", new { seasonEndYear = 2027 }))
        {
            var body = await competing.Content.ReadAsStringAsync();
            Check(competing.StatusCode == HttpStatusCode.Conflict && body.Contains("depth_charts") && body.Contains(id.ToString()), "Shared lock did not return depth run metadata.");
        }
        var held = (await client.GetFromJsonAsync<DepthChartRunResponse>($"/api/depth-charts/runs/{id}"))!;
        Check(held.Progress.TotalTargets is null && held.Progress.CanCancel, "Discovery reported a fabricated total or lost cancellation.");
        using (var cancelled = await client.PostAsync($"/api/depth-charts/runs/{id}/cancel", null)) Check(cancelled.StatusCode == HttpStatusCode.Accepted, "Depth cancellation was not accepted.");
        await WaitAsync(async () => (await client.GetFromJsonAsync<DepthChartRunResponse>($"/api/depth-charts/runs/{id}"))!.Progress.ExecutionState == "finished");
        var result = (await client.GetFromJsonAsync<DepthChartRunResponse>($"/api/depth-charts/runs/{id}"))!;
        Check(result.Status == "failed" && result.Seasons.Single().DiscoveryStatus == "cancelled", "API cancellation was not durably finalized.");
        state.Hold = false; state.CompletionFailures = 1;
        using var retryStart = await client.PostAsJsonAsync("/api/depth-charts/runs", new { seasonEndYears = new[] { 2027 } });
        Check(retryStart.StatusCode == HttpStatusCode.Accepted, "The shared lock was not released after cancellation persisted.");
        var retryId = (await retryStart.Content.ReadFromJsonAsync<DepthChartAcceptedResponse>())!.RunId;
        await state.CompletionFailed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await WaitAsync(async () => (await client.GetFromJsonAsync<DepthChartRunResponse>($"/api/depth-charts/runs/{retryId}"))!.Progress.ExecutionState == "finalization_pending");
        using (var competing = await client.PostAsJsonAsync("/api/scraping/runs", new { seasonEndYear = 2027 }))
            Check(competing.StatusCode == HttpStatusCode.Conflict, "A depth finalization failure released the shared job lock.");
        using (var cancellation = await client.PostAsync($"/api/depth-charts/runs/{retryId}/cancel", null))
            Check(cancellation.StatusCode == HttpStatusCode.Conflict, "Depth finalization accepted cancellation.");
        await app.StopAsync();
        await using (var scope = app.Services.CreateAsyncScope())
            Check((await scope.ServiceProvider.GetRequiredService<IDepthChartService>().GetRunAsync(retryId))!.Status == "succeeded",
                "Stopping during depth finalization lost the known successful workflow outcome.");
    }

    private static async Task WaitAsync(Func<Task<bool>> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!await predicate()) await Task.Delay(25, timeout.Token);
    }
    private static async Task RejectAsync(Func<Task> operation, string message)
    { try { await operation(); } catch (ArgumentException) { return; } throw new InvalidOperationException(message); }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class State
    {
        public ParsedCatalogTeam[] Teams { get; } = new TeamCatalogHtmlParser().Parse(DepthChartParserVerification.Read("league-2027.html"),
            new Uri("https://www.basketball-reference.com/leagues/NBA_2027.html"), 2027).Teams.ToArray();
        public Dictionary<string, string> Bodies { get; } = new();
        public Dictionary<string, short> Statuses { get; } = new();
        public Dictionary<string, string> Errors { get; } = new();
        public bool CatalogFails { get; set; }
        public bool CatalogIdentityFails { get; set; }
        public short? FailedCatalogYear { get; set; }
        public int ChartCalls { get; set; }
        public bool Hold { get; set; }
        public int CompletionFailures;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource CompletionFailed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
    private sealed class Catalog(State state) : ITeamCatalogHtmlParser
    {
        public string ParserVersion => "workflow-catalog-v1";
        public ParsedTeamCatalog Parse(string html, Uri sourceUrl, short seasonEndYear)
        {
            if (state.CatalogFails || state.FailedCatalogYear == seasonEndYear) throw new InvalidDataException("Fixture catalog unavailable.");
            return new(state.CatalogIdentityFails ? [.. state.Teams, new("ZZZ", "Unknown identity", "https://www.basketball-reference.com/teams/ZZZ/2027.html", "Eastern")] : state.Teams, Hash("catalog"));
        }
    }
    private sealed class CompletionInterceptor(State state) : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("UPDATE", StringComparison.OrdinalIgnoreCase)
                && command.CommandText.Contains("scrape_runs", StringComparison.OrdinalIgnoreCase)
                && Interlocked.CompareExchange(ref state.CompletionFailures, 0, 1) == 1)
            {
                state.CompletionFailed.TrySetResult();
                throw new TimeoutException("Fixture terminal persistence failure.");
            }
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
    }
    private sealed class Chart : IDepthChartHtmlParser
    {
        public string ParserVersion => "workflow-chart-v1";
        public ParsedDepthChart Parse(string html, Uri sourceUrl, short seasonEndYear, string brefCode, string teamName)
        {
            if (brefCode == "CHI") return new([], [], Hash($"{seasonEndYear}:{brefCode}:empty"));
            var rollback = html == "rollback";
            return new([new(rollback ? "rollback01" : "wfplayer01", "Source display name", "PG", 1, "Point Guard",
                0m, html == "B" ? 2m : 1m, null, 0m, -0.2m, rollback ? "rollback-sentinel" : "fixture")], [], Hash($"{seasonEndYear}:{brefCode}:{html}"));
        }
    }
    private sealed class Source(NbaDbContext db, State state) : ISourceDocumentService
    {
        public Task<CapturedDocument> FetchAsync(ScrapeRunContext context, Uri url, CancellationToken cancellationToken = default) =>
            FetchAsync(new SourceCaptureContext(context.RunId, context.ParserVersion, "box_scores"), url, cancellationToken);
        public async Task<CapturedDocument> FetchAsync(SourceCaptureContext context, Uri url, CancellationToken cancellationToken = default)
        {
            state.Started.TrySetResult();
            if (state.Hold) await Task.Delay(Timeout.Infinite, cancellationToken);
            var catalog = url.AbsolutePath.StartsWith("/leagues/", StringComparison.Ordinal);
            var code = catalog ? "CATALOG" : url.Segments[2].Trim('/');
            if (!catalog) state.ChartCalls++;
            var body = Encoding.UTF8.GetBytes(state.Bodies.GetValueOrDefault(code, "A"));
            var snapshot = new SourceSnapshot
            {
                RunId = context.RunId, Url = url.AbsoluteUri, ParserVersion = context.ParserVersion,
                HttpStatus = state.Statuses.GetValueOrDefault(code, (short)200), BodySha256 = Hash(Encoding.UTF8.GetString(body)),
                RawHtmlPath = "/fixture/depth-evidence.html", ErrorText = state.Errors.GetValueOrDefault(code), FetchedAt = DateTimeOffset.UtcNow
            };
            db.SourceSnapshots.Add(snapshot); await db.SaveChangesAsync(cancellationToken);
            return new(snapshot, body);
        }
    }
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Contracts;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Games.Models;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.Scraping;
using NbaBetMotor.Infrastructure.Scraping.Nba;
using Npgsql;

/// <summary>Real API, coordinator, source capture, parsers and reconciliation with fake source HTTP only.</summary>
static class NbaApiWorkflowVerification
{
    private const string SourceUrl = "https://www.nba.com/game/cle-vs-phi-0022600006/box-score";
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_", StringComparison.Ordinal) == true, "NBA API checks require an isolated test database.");
        var database = "nba_scrape_workflow_test_nba_api_" + Guid.NewGuid().ToString("N")[..10];
        var rawDirectory = Path.Combine(Path.GetTempPath(), "nba-api-raw-" + Guid.NewGuid().ToString("N"));
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = database;
        try
        {
            using var fixture = Assembly.GetExecutingAssembly().GetManifestResourceStream("NbaSourceFixtures.cle-phi-0022600006.next-data.json")
                ?? throw new InvalidOperationException("The observed NBA API source fixture is missing.");
            using var reader = new StreamReader(fixture);
            var json = await reader.ReadToEndAsync();
            var parsed = new NbaPageParser().Parse(json, new Uri(SourceUrl), "0022600006", 2027);
            var source = new Source("<html><script id='__NEXT_DATA__' type='application/json'>" + json + "</script></html>");
            var bref = new NoBref();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { ApplicationName = typeof(ScrapingController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
            builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString, ["Scraping:RawHtmlDirectory"] = rawDirectory });
            builder.Services.AddInfrastructure(builder.Configuration); builder.Services.AddApplication();
            builder.Services.AddSingleton<INbaClient>(source); builder.Services.AddSingleton<IBasketballReferenceClient>(bref);
            builder.Services.AddSingleton<ScrapeJobCoordinator>();
            builder.Services.AddHostedService(provider => provider.GetRequiredService<ScrapeJobCoordinator>());
            builder.Services.AddControllers().AddApplicationPart(typeof(ScrapingController).Assembly);
            await using var app = builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>(); app.MapControllers();
            Seeded seed;
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
                await db.Database.MigrateAsync(); seed = await Seed(db, parsed);
            }
            await app.StartAsync();
            var jobs = app.Services.GetRequiredService<ScrapeJobCoordinator>();
            await Wait(() => Task.FromResult(jobs.IsReady));
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(15) };
            try
            {
                foreach (var invalid in new[]
                {
                    new { seasonEndYear = 2027, mode = "historical", provider = "nba", sourceGameUrl = SourceUrl },
                    new { seasonEndYear = 2027, mode = "manual", provider = "nba", sourceGameUrl = "https://example.com/game/0022600006" },
                    new { seasonEndYear = 2027, mode = "manual", provider = "basketball_reference", sourceGameUrl = SourceUrl }
                })
                {
                    using var response = await client.PostAsJsonAsync("/api/scraping/runs", invalid);
                    Check(response.StatusCode == HttpStatusCode.BadRequest, "Unsupported NBA mode/provider/origin is rejected before an HTTP source request.");
                }
                Check(source.Calls == 0 && bref.Calls == 0, "Invalid starts produce no source traffic.");
                var firstRun = await Start(client);
                var first = await Terminal(client, jobs, firstRun, "succeeded");
                Check(first.Run is { Provider: SourceProviders.Nba, SourceGameUrl: SourceUrl, ParserVersion: NbaPageParser.ParserVersion }
                    && first.SourceSnapshots.Single() is { Provider: SourceProviders.Nba, HttpStatus: 200, ContentType: "text/html; charset=utf-8" },
                    "The real API persists and returns matching NBA run and source content-type provenance.");
                var pending = (await client.GetFromJsonAsync<SourceImportPage>("/api/source-imports?status=pending_identity"))!;
                Check(pending.Total == 1 && pending.Items.Single() is { Status: "pending_identity", GameId: null },
                    "A fetched NBA page waits for explicit identity resolution without guessing a canonical game.");
                var importId = pending.Items.Single().ImportId;
                var detail = (await client.GetFromJsonAsync<SourceImportDetail>($"/api/source-imports/{importId}"))!;
                Check(detail.Players.Count == 34 && detail.Teams.Count == 2 && detail.Players.All(player => player.PlayerId is null),
                    "Source-review DTOs contain the actual complete roster and no automatic name-based player mapping.");
                await using (var scope = app.Services.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
                    Check(await db.Games.CountAsync() == 0, "Pending identity review creates no fabricated canonical game.");
                    var captured = await db.SourceSnapshots.SingleAsync(snapshot => snapshot.RunId == firstRun);
                    var bytes = await File.ReadAllBytesAsync(captured.RawHtmlPath!);
                    Check(bytes.SequenceEqual(source.Body) && captured.BodySha256 == Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                        "Source capture retains the original fixture HTTP bytes and a matching content hash.");
                }
                var resolve = new ResolveSourceImportRequest(detail.Summary.Version,
                    parsed.AwayTeam.Players.Concat(parsed.HomeTeam.Players).Select(player => new SourcePlayerMapping(player.SourcePlayerId, seed.Players[player.SourcePlayerId])).ToArray(),
                    [new SourceTeamMapping(parsed.AwayTeam.SourceTeamId, seed.Away), new SourceTeamMapping(parsed.HomeTeam.SourceTeamId, seed.Home)],
                    "Explicit isolated API fixture identity choices.");
                using var publication = await client.PostAsJsonAsync($"/api/source-imports/{importId}/resolve", resolve);
                Check(publication.IsSuccessStatusCode, "Explicit source identity choices publish a consistent NBA source.");
                var published = (await publication.Content.ReadFromJsonAsync<SourceImportDetail>())!;
                Check(published.Summary is { Status: "published", Version: 2, GameId: > 0 },
                    "Publication persists status and optimistic version despite warning-repository ChangeTracker.Clear.");
                var gameId = published.Summary.GameId!.Value;
                var list = (await client.GetFromJsonAsync<BoxScoreListPage>("/api/box-scores?provider=nba&seasonEndYear=2027"))!;
                Check(list.Total == 1 && list.Items.Single() is { GameId: var listedId, BrefGameId: null, DataStatus: "available" }
                    && listedId == gameId && list.Items.Single().Sources.SequenceEqual(new[] { SourceProviders.Nba }),
                    "NBA filtering returns one canonical box-score row with a nullable BRef identity and explicit source badge.");
                var brefList = (await client.GetFromJsonAsync<BoxScoreListPage>("/api/box-scores?provider=basketball_reference&seasonEndYear=2027"))!;
                Check(brefList.Total == 0, "BRef dimension aliases alone do not claim BRef box-score evidence.");
                var full = (await client.GetFromJsonAsync<GameDetailResponse>($"/api/games/{gameId}"))!;
                Check(full.Players.Count == 34 && full.Players.Count(player => player.Basic is not null) == 19 && full.Scopes.Count == 5
                    && full.Teams.All(team => team.Basic is { Tov: null }) && full.Warnings.Count == 2,
                    "The game API exposes only observed played-player basics and preserves unknown team TOV warnings.");
                var quarter = (await client.GetFromJsonAsync<GameDetailResponse>($"/api/games/{gameId}?scopeNo=1"))!;
                Check(quarter.Teams.All(team => team.Basic is null) && quarter.Players.All(player => player.Basic is null),
                    "A real quarter route does not invent absent NBA period-basic statistics.");
                var before = await CanonicalState(app.Services, gameId);
                var replayRun = await Start(client);
                var replay = await Terminal(client, jobs, replayRun, "succeeded");
                Check(replay.Run.Progress is { ImportedGames: 0, SkippedGames: 1 }, "A replay reports matched evidence as already saved rather than newly imported.");
                var replayGames = (await client.GetFromJsonAsync<ScrapeGamePage>($"/api/scraping/runs/{replayRun}/games?group=saved"))!;
                Check(replayGames.Items.Single().Status == ScrapeGameStatuses.AlreadySaved, "Replay tracking preserves imported/already-saved summary semantics.");
                Check(await CanonicalState(app.Services, gameId) == before, "A second observation neither duplicates the canonical game nor changes its selected facts or provenance.");
                var sources = (await client.GetFromJsonAsync<SourceImportSummary[]>($"/api/games/{gameId}/sources"))!;
                Check(sources.Length == 2 && sources.Any(value => value.Status == "matched") && sources.Any(value => value is { Status: "published", Version: 2 }),
                    "Independent immutable source observations retain published and matched outcomes.");
                using (var stale = await client.PostAsJsonAsync($"/api/source-imports/{importId}/resolve", resolve))
                {
                    Check(stale.StatusCode == HttpStatusCode.Conflict, "A stale source-review version returns HTTP409.");
                    using var problem = await stale.Content.ReadFromJsonAsync<JsonDocument>();
                    Check(problem!.RootElement.GetProperty("title").GetString() == "Source import changed", "Source conflicts retain the stable problem-details title.");
                }
                Check(await CanonicalState(app.Services, gameId) == before, "A rejected stale review cannot modify approved source selections or canonical facts.");
                source.Forbidden = true;
                var blockedRun = await Start(client);
                var blocked = await Terminal(client, jobs, blockedRun, "failed");
                Check(blocked.Run.ErrorText!.Contains("HTTP 403", StringComparison.Ordinal) && blocked.SourceSnapshots.Single().HttpStatus == 403,
                    "An NBA403 keeps the blocked response and reports a clear run failure.");
                var noGames = (await client.GetFromJsonAsync<ScrapeGamePage>($"/api/scraping/runs/{blockedRun}/games?group=unsaved"))!;
                Check(noGames.Total == 0 && noGames.Items.Count == 0, "A pre-parse access failure creates no fake game date or target row.");
                using var retryResponse = await client.PostAsJsonAsync($"/api/scraping/runs/{blockedRun}/retry", new
                { gameKey = (string?)null, provider = "basketball_reference", sourceGameUrl = "https://example.com/other" });
                Check(retryResponse.StatusCode == HttpStatusCode.Accepted, "A failed NBA run without game rows can retry its original source URL.");
                var retryId = (await retryResponse.Content.ReadFromJsonAsync<ScrapeAcceptedResponse>())!.RunId;
                var retried = await Terminal(client, jobs, retryId, "failed");
                Check(retried.Run is { Provider: SourceProviders.Nba, SourceGameUrl: SourceUrl, ParentRunId: var parent } && parent == blockedRun,
                    "Retry ignores client attempts to switch provider or source origin and retains parent lineage.");
                Check(bref.Calls == 0 && !app.Services.GetRequiredService<BasketballReferenceRequestLimiter>().IsBlocked,
                    "NBA failure/retry does not call or block the BRef provider.");
                await VerifyParentGuard(app.Services, blockedRun);
                Check(await CanonicalState(app.Services, gameId) == before, "Failed NBA access and retry leave existing canonical data untouched.");
            }
            finally { await app.StopAsync(); }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
            if (Directory.Exists(rawDirectory)) Directory.Delete(rawDirectory, recursive: true);
        }
        Console.WriteLine($"NBA API workflow verification passed: {_checks} assertions, real API/coordinator/database and fake source HTTP.");
    }

    private sealed record Seeded(long Away, long Home, Dictionary<string, long> Players);
    private static async Task<Seeded> Seed(NbaDbContext db, ParsedNbaGame source)
    {
        var season = new Season { StartYear = 2026, EndYear = 2027, Label = "2026-27" };
        var franchises = new[] { new Franchise { Name = "Cleveland Cavaliers" }, new Franchise { Name = "Philadelphia 76ers" } };
        db.Seasons.Add(season); db.Franchises.AddRange(franchises); await db.SaveChangesAsync();
        var away = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = franchises[0].FranchiseId, Name = franchises[0].Name, BrefCode = "CLE" };
        var home = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = franchises[1].FranchiseId, Name = franchises[1].Name, BrefCode = "PHI" };
        db.TeamSeasons.AddRange(away, home);
        var players = source.AwayTeam.Players.Concat(source.HomeTeam.Players).Select((value, index) =>
            (Source: value.SourcePlayerId, Player: new Player { BrefPlayerId = "nbaapifixture" + index, FullName = value.FullName })).ToArray();
        db.Players.AddRange(players.Select(value => value.Player)); await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        return new Seeded(away.TeamSeasonId, home.TeamSeasonId, players.ToDictionary(value => value.Source, value => value.Player.PlayerId));
    }
    private static async Task<long> Start(HttpClient client)
    {
        using var response = await client.PostAsJsonAsync("/api/scraping/runs", new
        { seasonEndYear = 2027, mode = "manual", provider = SourceProviders.Nba, sourceGameUrl = SourceUrl });
        Check(response.StatusCode == HttpStatusCode.Accepted && response.Headers.Location is not null, "NBA manual start returns HTTP202 with a run location.");
        return (await response.Content.ReadFromJsonAsync<ScrapeAcceptedResponse>())!.RunId;
    }
    private static async Task<ScrapeRunDetailResponse> Terminal(HttpClient client, ScrapeJobCoordinator jobs, long id, string status)
    {
        ScrapeRunDetailResponse? result = null;
        await Wait(async () =>
        {
            result = await client.GetFromJsonAsync<ScrapeRunDetailResponse>($"/api/scraping/runs/{id}");
            return result!.Run.Status != ScrapeRunStatuses.Running && result.Run.ExecutionState == "finished" && jobs.GetActiveRun() is null;
        });
        Check(result!.Run.Status == status, $"NBA run reached {result.Run.Status}, expected {status}: {result.Run.ErrorText}");
        return result;
    }
    private static async Task VerifyParentGuard(IServiceProvider services, long parent)
    {
        await using var scope = services.CreateAsyncScope();
        var runs = scope.ServiceProvider.GetRequiredService<IScrapeRunService>();
        foreach (var request in new[]
        {
            new ScrapeRequest { SeasonEndYear = 2027, Mode = ScrapeRunModes.Manual, ParentRunId = parent },
            new ScrapeRequest { SeasonEndYear = 2027, Mode = ScrapeRunModes.Manual, ParentRunId = parent, Provider = SourceProviders.Nba,
                ParserVersion = NbaPageParser.ParserVersion, SourceGameUrl = "https://www.nba.com/game/cle-vs-phi-0022600007" }
        })
        {
            try { await runs.StartAsync(request); throw new InvalidOperationException("A retry switched its parent's provider/source URL."); }
            catch (ArgumentException) { Check(true, "The run service independently rejects provider or source-URL changes on retry."); }
        }
    }
    private static async Task<string> CanonicalState(IServiceProvider services, long gameId)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        Check(await db.Games.CountAsync() == 1, "There is exactly one canonical game across observations and retries.");
        return JsonSerializer.Serialize(new
        {
            Game = await db.Games.SingleAsync(game => game.GameId == gameId),
            Teams = await db.GameTeams.Where(value => value.GameId == gameId).OrderBy(value => value.TeamSeasonId).ToArrayAsync(),
            Players = await db.GamePlayers.Where(value => value.GameId == gameId).OrderBy(value => value.PlayerId).ToArrayAsync(),
            TeamFacts = await db.TeamBoxScores.IgnoreQueryFilters().Where(value => value.GameId == gameId).OrderBy(value => value.TeamSeasonId).ThenBy(value => value.ScopeNo).ToArrayAsync(),
            PlayerFacts = await db.PlayerBoxScores.IgnoreQueryFilters().Where(value => value.GameId == gameId).OrderBy(value => value.PlayerId).ThenBy(value => value.ScopeNo).ToArrayAsync(),
            Lines = await db.LineScores.Where(value => value.GameId == gameId).OrderBy(value => value.TeamSeasonId).ThenBy(value => value.ScopeNo).ToArrayAsync(),
            Coverage = await db.BoxScoreCoverage.Where(value => value.GameId == gameId).OrderBy(value => value.TeamSeasonId).ThenBy(value => value.ScopeNo).ThenBy(value => value.Dataset).ToArrayAsync(),
            Warnings = await db.BoxScoreWarnings.IgnoreQueryFilters().Where(value => value.GameId == gameId).OrderBy(value => value.WarningId).ToArrayAsync()
        });
    }
    private static async Task Wait(Func<Task<bool>> condition)
    {
        for (var attempt = 0; attempt < 1000; attempt++) { if (await condition()) return; await Task.Delay(20); }
        throw new TimeoutException("NBA API workflow did not reach the expected state.");
    }
    private static void Check(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); _checks++; }
    private sealed class Source(string html) : INbaClient
    {
        public readonly byte[] Body = Encoding.UTF8.GetBytes(html);
        public volatile bool Forbidden;
        public int Calls;
        public Task<FetchedDocument> FetchAsync(Uri url, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); Interlocked.Increment(ref Calls);
            return Task.FromResult(Forbidden
                ? new FetchedDocument(url, 403, Encoding.UTF8.GetBytes("<html><h1>Access Denied</h1></html>"), "NBA returned HTTP 403.", "text/html; charset=utf-8")
                : new FetchedDocument(url, 200, Body, ContentType: "text/html; charset=utf-8"));
        }
    }
    private sealed class NoBref : IBasketballReferenceClient
    {
        public int Calls;
        public Task<FetchedDocument> FetchAsync(Uri url, CancellationToken cancellationToken = default)
        { Interlocked.Increment(ref Calls); throw new InvalidOperationException("An NBA API run attempted a BRef source request."); }
    }
}

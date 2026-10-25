using System.Collections.Concurrent;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
using NbaBetMotor.Application.Abstractions.Games;
using NbaBetMotor.Application.Games.Models;
using NbaBetMotor.Application.Listing;
using NbaBetMotor.Application.Reviews;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class BoxScoreListingVerification
{
    private static readonly Dictionary<string, string> FixtureIds = new();
    private static string FixtureId(string key)
    {
        if (!FixtureIds.TryGetValue(key, out var id))
        {
            id = new DateOnly(2020, 1, 1).AddDays(FixtureIds.Count).ToString("yyyyMMdd") + "0BOS";
            FixtureIds.Add(key, id);
        }
        return id;
    }

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_") == true, "An isolated database is required.");
        var name = "nba_scrape_workflow_test_listing_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString);
        await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            var capture = new Capture();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { ApplicationName = typeof(BoxScoresController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
            builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString });
            builder.Services.AddInfrastructure(builder.Configuration); builder.Services.AddApplication();
            builder.Services.AddDbContext<NbaDbContext>((_, options) => options.AddInterceptors(capture));
            builder.Services.AddControllers().AddApplicationPart(typeof(BoxScoresController).Assembly);
            await using var app = builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>(); app.MapControllers();
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
                await db.Database.MigrateAsync(); await SeedAsync(db);
            }
            await VerifyQueriesAsync(app.Services, capture);
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            await VerifyApiAsync(client);
            await app.StopAsync();
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine("Box score listing verification passed: SQL filtering/count/paging, distinct game rows, review visibility, resource-specific options and legacy games API.");
    }

    private static async Task SeedAsync(NbaDbContext db)
    {
        var seasons = new Dictionary<short, Season>();
        foreach (short year in new short[] { 2025, 2026, 2027, 2028 })
        {
            var season = new Season { StartYear = (short)(year - 1), EndYear = year, Label = $"{year - 1}-{year % 100:00}" };
            seasons.Add(year, season); db.Seasons.Add(season);
        }
        var franchises = new[] { new Franchise { Name = "Boston Celtics" }, new Franchise { Name = "Los Angeles Lakers" }, new Franchise { Name = "100% Percent Club" } };
        db.Franchises.AddRange(franchises); await db.SaveChangesAsync();
        var teams = new Dictionary<(short, string), TeamSeason>();
        foreach (var year in new short[] { 2025, 2026, 2027 })
            for (var i = 0; i < franchises.Length; i++)
            {
                var code = new[] { "BOS", "LAL", "PCT" }[i];
                var team = new TeamSeason { SeasonId = seasons[year].SeasonId, FranchiseId = franchises[i].FranchiseId, BrefCode = code, Name = franchises[i].Name };
                teams[(year, code)] = team; db.TeamSeasons.Add(team);
            }
        var run = new ScrapeRun { Mode = "manual", ParserVersion = "listing-fixture", Status = "succeeded" };
        db.ScrapeRuns.Add(run); await db.SaveChangesAsync();
        var source = new SourceSnapshot { RunId = run.RunId, Url = "https://www.basketball-reference.com/fixture", ParserVersion = run.ParserVersion };
        db.SourceSnapshots.Add(source); await db.SaveChangesAsync();
        await AddGameAsync("old-available", 2025, new DateOnly(2025, 1, 1), 2);
        await AddGameAsync("old-review-only", 2026, new DateOnly(2026, 1, 1), 0, "pending");
        for (var i = 0; i < 28; i++)
        {
            var key = i switch { 0 => "scheduled", 1 => "final-missing", 2 => "partial", 3 => "quarantine", 4 => "protected", 5 => "approved", 6 => "historical-only", 7 => "percent-name", _ => $"available-{i}" };
            var count = i switch { 0 or 1 => 0, 2 => 1, _ => 2 };
            var review = i switch { 3 => "pending", 4 => "draft", 5 => "approved", _ => null };
            await AddGameAsync(key, 2027, new DateOnly(2026, 10, i == 27 ? 21 : 20), count, review,
                keepsApproved: i == 4, historical: i == 6, specialTeam: i == 7, scheduled: i == 0, swapSides: i % 2 == 0);
        }
        await AddGameAsync("non-regular", 2027, new DateOnly(2026, 10, 22), 0, regular: false);
        db.ChangeTracker.Clear();

        async Task AddGameAsync(string key, short year, DateOnly date, int basicCount, string? reviewStatus = null,
            bool keepsApproved = false, bool historical = false, bool specialTeam = false, bool scheduled = false, bool regular = true, bool swapSides = false)
        {
            var game = new Game { SeasonId = seasons[year].SeasonId, BrefGameId = FixtureId(key), GameDate = date,
                GameType = regular ? GameTypes.RegularSeason : GameTypes.Playoffs, CountsTowardRegularSeason = regular,
                Status = scheduled ? GameStatuses.Scheduled : GameStatuses.Final };
            db.Games.Add(game); await db.SaveChangesAsync();
            var home = teams[(year, swapSides ? "BOS" : "LAL")];
            var away = teams[(year, specialTeam ? "PCT" : swapSides ? "LAL" : "BOS")];
            var sides = new[] { new GameTeam { GameId = game.GameId, SeasonId = game.SeasonId, TeamSeasonId = home.TeamSeasonId, Side = "home", ReportedScore = scheduled ? null : 100 },
                new GameTeam { GameId = game.GameId, SeasonId = game.SeasonId, TeamSeasonId = away.TeamSeasonId, Side = "away", ReportedScore = scheduled ? null : 99 } };
            db.GameTeams.AddRange(sides); db.GameScopes.Add(new GameScope { GameId = game.GameId, ScopeNo = 0 });
            await db.SaveChangesAsync();
            db.TeamBoxScores.AddRange(sides.Take(basicCount).Select(side => new TeamBoxScore
                { GameId = game.GameId, TeamSeasonId = side.TeamSeasonId, ScopeNo = 0, Pts = side.ReportedScore, SourceSnapshotId = source.SnapshotId }));
            if (reviewStatus is not null || historical)
            {
                db.DataReviewCases.Add(new DataReviewCase
                {
                    GameId = game.GameId, SourceSnapshotId = source.SnapshotId, SourceFingerprint = new string('a', 64),
                    SourceJson = JsonSerializer.Serialize(new GameImportBatch { Game = game, SourceSnapshotId = source.SnapshotId, GameTeams = sides }),
                    Status = reviewStatus ?? "approved", IsCurrent = !historical, KeepsApprovedData = keepsApproved,
                    CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow
                });
            }
            await db.SaveChangesAsync();
        }
    }

    private static async Task VerifyQueriesAsync(IServiceProvider services, Capture capture)
    {
        await using var scope = services.CreateAsyncScope();
        var query = scope.ServiceProvider.GetRequiredService<IBoxScoreListQueryService>();
        capture.Commands.Clear();
        var first = await query.ListAsync(new());
        Check(first.Total == 30 && first.Items.Count == 25 && first.PageSize == 25, "Default paging or the regular-season scope is incorrect.");
        Check(capture.Commands.Count == 2 && capture.Commands.Any(sql => sql.Contains("count(*)", StringComparison.OrdinalIgnoreCase))
            && capture.Commands.Any(sql => sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)), "List filtering/paging performed per-game or in-memory reads.");
        capture.Commands.Clear();
        var second = await query.ListAsync(new(Page: 2));
        Check(second.Total == first.Total && second.Items.Count == 5
            && first.Items.Concat(second.Items).Select(row => row.GameId).Distinct().Count() == 30,
            "Pagination duplicated or lost game rows.");
        Check(capture.Commands.Count == 2 && capture.Commands.Any(sql => sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase)), "Second-page offset was not applied in SQL.");
        var current = await query.ListAsync(new(SeasonEndYear: 2027, PageSize: 100));
        Check(current.Total == 28 && current.Items.Select(row => row.GameId).SequenceEqual(current.Items.OrderByDescending(row => row.GameDate).ThenByDescending(row => row.GameId).Select(row => row.GameId)),
            "The page order is not deterministic for same-date games.");
        var rows = current.Items.ToDictionary(row => row.BrefGameId!);
        Check(rows[FixtureId("scheduled")].DataStatus == "missing" && rows[FixtureId("final-missing")].DataStatus == "missing" && rows[FixtureId("partial")].DataStatus == "partial", "Schedule/final status was treated as saved statistics.");
        Check(rows[FixtureId("quarantine")] is { DataStatus: "missing", ReviewStatus: "pending" }
            && rows[FixtureId("protected")] is { DataStatus: "available", ReviewStatus: "draft" }
            && rows[FixtureId("approved")] is { DataStatus: "available", ReviewStatus: "approved" }
            && rows[FixtureId("historical-only")].ReviewStatus is null,
            "Review quarantine, protected approvals, or current-review identity was bypassed.");
        Check(rows[FixtureId("quarantine")].Sources.Contains(SourceProviders.BasketballReference),
            "Quarantined BRef review evidence disappeared from source badges.");
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        Check(await db.TeamBoxScores.IgnoreQueryFilters().CountAsync(score => score.GameId == rows[FixtureId("quarantine")].GameId) == 2,
            "Quarantine test did not contain hidden raw statistics.");
        var combined = await query.ListAsync(new(SeasonEndYear: 2027, Team: " bOs ", DataStatus: "available", ReviewStatus: "draft"));
        Check(combined.Total == 1 && combined.Items.Single().BrefGameId == FixtureId("protected"), "Combined case-insensitive code/data/review filters failed.");
        Check((await query.ListAsync(new(Team: "Celtics", FromDate: new(2026, 10, 21), ToDate: new(2026, 10, 21)))).Total == 1,
            "Name/date filters were not applied inclusively.");
        Check((await query.ListAsync(new(Team: "%"))).Items.Single().BrefGameId == FixtureId("percent-name"), "Team text was interpreted as a wildcard.");
        Check((await query.ListAsync(new(ReviewStatus: "none", PageSize: 100))).Items.Any(row => row.BrefGameId == FixtureId("historical-only")), "A historical review counted as the current review.");
        Check((await query.ListAsync(new(Page: 100))).Items.Count == 0, "An out-of-range page did not return an empty page.");
        foreach (var filter in new[] { new BoxScoreListFilter(PageSize: 101), new(Page: 0), new(SeasonEndYear: 1946), new(FromDate: new(2026, 10, 21), ToDate: new(2026, 10, 20)), new(DataStatus: "unknown"), new(ReviewStatus: "superseded") })
            await RejectAsync(() => query.ListAsync(filter));
        var options = scope.ServiceProvider.GetRequiredService<IListFilterOptionsQueryService>();
        var boxOptions = await options.GetBoxScoreOptionsAsync(2025);
        var reviewOptions = await options.GetReviewOptionsAsync(2026);
        Check(boxOptions.Seasons.Select(season => season.SeasonEndYear).SequenceEqual(new short[] { 2027, 2026, 2025 })
            && boxOptions.Teams.Count == 2 && boxOptions.Teams.All(team => team.SeasonEndYear == 2025), "Box-score options included a placeholder season or unused team.");
        Check(reviewOptions.Seasons.Select(season => season.SeasonEndYear).SequenceEqual(new short[] { 2027, 2026 })
            && reviewOptions.Teams.Count == 2 && reviewOptions.Teams.All(team => team.SeasonEndYear == 2026), "Review options were borrowed from the box-score scope.");
        var reviewPage = await scope.ServiceProvider.GetRequiredService<IDataReviewService>().ListAsync(new(SeasonEndYear: 2027, Team: "bOs"));
        Check(reviewPage.Total == 3 && reviewPage.PageSize == 25, "Review team-code filtering or the shared page-size default failed.");
    }

    private static async Task VerifyApiAsync(HttpClient client)
    {
        var page = await client.GetFromJsonAsync<BoxScoreListPage>("/api/box-scores");
        Check(page is { Total: 30, Page: 1, PageSize: 25 } && page.Items.Count == 25, "Box-score HTTP response did not preserve the paged contract.");
        using var legacy = await client.GetFromJsonAsync<JsonDocument>("/api/games?seasonEndYear=2027");
        Check(legacy!.RootElement.ValueKind == JsonValueKind.Array && legacy.RootElement.GetArrayLength() == 28, "Legacy /api/games array contract changed.");
        Check((await client.GetFromJsonAsync<ListFilterOptionsResponse>("/api/box-scores/filter-options?seasonEndYear=2025"))!.Teams.Count == 2,
            "Box-score filter options were not exposed through HTTP.");
        Check((await client.GetFromJsonAsync<ListFilterOptionsResponse>("/api/data-reviews/filter-options?seasonEndYear=2026"))!.Teams.Count == 2,
            "Review filter options were not exposed through HTTP.");
        var reviews = await client.GetFromJsonAsync<ReviewPage>("/api/data-reviews?seasonEndYear=2027&team=bOs");
        Check(reviews is { Total: 3, PageSize: 25 }, "Review HTTP code filter/default size did not match the list contract.");
        foreach (var url in new[] { "/api/box-scores?pageSize=101", "/api/box-scores?dataStatus=unknown", "/api/box-scores?reviewStatus=superseded", "/api/box-scores/filter-options?seasonEndYear=1946", "/api/data-reviews/filter-options?seasonEndYear=1946" })
        { using var response = await client.GetAsync(url); Check(response.StatusCode == HttpStatusCode.BadRequest, "Invalid list filters were not rejected with HTTP 400."); }
    }

    private static async Task RejectAsync(Func<Task> operation)
    { try { await operation(); } catch (ArgumentException) { return; } throw new InvalidOperationException("Invalid list filters were accepted."); }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class Capture : DbCommandInterceptor
    {
        public ConcurrentQueue<string> Commands { get; } = new();
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Commands.Enqueue(command.CommandText); return base.ReaderExecutingAsync(command, eventData, result, cancellationToken); }
    }
}

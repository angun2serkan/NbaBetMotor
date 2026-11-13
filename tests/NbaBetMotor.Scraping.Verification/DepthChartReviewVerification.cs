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
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class DepthChartReviewVerification
{
    private static int checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_") == true, "An isolated database is required.");
        var name = "nba_scrape_workflow_test_depth_reviews_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { ApplicationName = typeof(DepthChartReviewsController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
            builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString });
            builder.Services.AddInfrastructure(builder.Configuration); builder.Services.AddApplication();
            builder.Services.AddControllers().AddApplicationPart(typeof(DepthChartReviewsController).Assembly);
            await using var app = builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>(); app.MapControllers();
            long teamId, missingId, secondSeasonTeam;
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>(); await db.Database.MigrateAsync();
                (teamId, missingId, secondSeasonTeam) = await SeedAsync(db);
            }
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            await VerifyAsync(client, app.Services, teamId, missingId, secondSeasonTeam);
            await app.StopAsync();
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Depth chart review verification passed: {checks} checks; independent human review, exact-version invalidation, stale/concurrent conflicts, season summaries, append-only history and HTTP validation.");
    }

    private static async Task VerifyAsync(HttpClient client, IServiceProvider services, long teamId, long missingId, long secondSeasonTeam)
    {
        var url = $"/api/depth-charts/teams/{teamId}/review";
        var list = await ReadAsync<DepthChartReviewsResponse>(client, "/api/depth-charts/reviews");
        Check(list.SeasonEndYear == 2023 && list.Seasons.Select(s => s.SeasonEndYear).SequenceEqual(new short[] { 2023, 2024 }), "Default season/catalog incorrect.");
        Check(list.Items.Count == 2 && list.Summary == new DepthChartReviewSummary(2, 1, 0, 0, 2), "Initial review counts must include pending missing charts.");
        var second = await ReadAsync<DepthChartReviewsResponse>(client, "/api/depth-charts/reviews?seasonEndYear=2024");
        Check(second.Items.Count == 1 && second.Items[0].Team.TeamSeasonId == secondSeasonTeam, "Review list leaked another season.");
        var initial = await ReadAsync<DepthChartReviewResponse>(client, url);
        Check(initial.Status == "pending" && initial.ReviewId is null && !initial.IsStale && initial.CurrentSourceVersionId > 0, "Source publication must not auto-approve a chart.");
        var missing = await ReadAsync<DepthChartReviewResponse>(client, $"/api/depth-charts/teams/{missingId}/review");
        Check(missing.Status == "pending" && missing.CurrentSourceVersionId is null, "Missing chart was classified as reviewed.");
        await StatusAsync(await client.PutAsJsonAsync($"/api/depth-charts/teams/{missingId}/review", new SaveDepthChartReviewRequest(1, null, null, "reviewed")), HttpStatusCode.NotFound);
        await StatusAsync(await client.GetAsync("/api/depth-charts/teams/9223372036854775807/review"), HttpStatusCode.NotFound);
        await StatusAsync(await client.GetAsync("/api/depth-charts/reviews?seasonEndYear=2001"), HttpStatusCode.BadRequest);
        await StatusAsync(await client.PutAsJsonAsync(url, Request(initial, "unknown")), HttpStatusCode.BadRequest);
        await StatusAsync(await client.PutAsJsonAsync(url, Request(initial, "reviewed") with { Notes = new string('x', 2001) }), HttpStatusCode.BadRequest);

        var approved = await SaveAsync(client, url, Request(initial, "reviewed") with { Notes = "  Pozisyonlar kontrol edildi.  " });
        Check(approved.Status == "reviewed" && approved.ReviewedAt is not null && approved.Notes == "Pozisyonlar kontrol edildi." && !approved.IsStale, "Approval was not persisted as the exact current pair.");
        await StatusAsync(await client.PutAsJsonAsync(url, Request(initial, "needs_changes")), HttpStatusCode.Conflict);
        list = await ReadAsync<DepthChartReviewsResponse>(client, "/api/depth-charts/reviews?seasonEndYear=2023");
        Check(list.Summary == new DepthChartReviewSummary(2, 1, 1, 0, 1), "Approved team progress not reflected in list.");

        var layout = await ReadAsync<DepthChartLayoutResponse>(client, $"/api/depth-charts/teams/{teamId}/layout");
        Check(layout.LayoutRevisionId == initial.LayoutRevisionId && layout.CurrentSourceVersionId == initial.CurrentSourceVersionId, "Review mutated the chart/layout.");
        var savedLayoutResponse = await client.PutAsJsonAsync($"/api/depth-charts/teams/{teamId}/layout", new SaveDepthChartLayoutRequest(
            layout.LayoutRevisionId, layout.CurrentSourceVersionId, layout.BaseSourceVersionId,
            layout.Cards.Select(c => new DepthChartLayoutPlacement(c.CardId, c.PlayerId, "SG", c.Order)).ToArray()));
        await StatusAsync(savedLayoutResponse, HttpStatusCode.OK);
        var staleLayout = await ReadAsync<DepthChartReviewResponse>(client, url);
        Check(staleLayout.Status == "pending" && staleLayout.IsStale && staleLayout.LastStatus == "reviewed" && staleLayout.ReviewId == approved.ReviewId,
            "A layout edit must invalidate current approval while preserving the earlier review.");
        await StatusAsync(await client.PutAsJsonAsync(url, Request(approved, "reviewed")), HttpStatusCode.Conflict);
        var changes = await SaveAsync(client, url, Request(staleLayout, "needs_changes") with { Notes = "Yedek sırası tekrar incelenecek." });
        Check(changes.Status == "needs_changes" && !changes.IsStale && changes.ReviewedAt is null, "Needs-changes state incorrect.");
        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
            var history = await db.TeamDepthChartReviews.Where(r => r.TeamSeasonId == teamId).OrderBy(r => r.ReviewId).ToArrayAsync();
            Check(history.Length == 2 && history[0].Status == "reviewed" && history[0].LayoutRevisionId is null && history[1].LayoutRevisionId == changes.LayoutRevisionId,
                "Review history was overwritten or attached to the wrong layout.");
            var chart = await db.TeamDepthCharts.AsTracking().SingleAsync(c => c.TeamSeasonId == teamId);
            var version = new TeamDepthChartVersion { TeamSeasonId = teamId, SourceSnapshotId = chart.LastSuccessfulSnapshotId,
                ParserVersion = "review-refresh", ContentSha256 = new string('c', 64) };
            db.Add(version); await db.SaveChangesAsync(); chart.CurrentVersionId = version.VersionId; await db.SaveChangesAsync();
        }
        var staleSource = await ReadAsync<DepthChartReviewResponse>(client, url);
        Check(staleSource.Status == "pending" && staleSource.IsStale && staleSource.LastStatus == "needs_changes" && staleSource.LayoutRevisionId == changes.LayoutRevisionId,
            "Source refresh must invalidate review even when the manual layout head is unchanged.");
        await StatusAsync(await client.PutAsJsonAsync(url, Request(changes, "reviewed")), HttpStatusCode.Conflict);
        list = await ReadAsync<DepthChartReviewsResponse>(client, "/api/depth-charts/reviews?seasonEndYear=2023");
        Check(list.Summary == new DepthChartReviewSummary(2, 1, 0, 0, 2), "Stale reviews must be excluded from current approval/change counts.");

        var concurrent = await Task.WhenAll(client.PutAsJsonAsync(url, Request(staleSource, "reviewed")), client.PutAsJsonAsync(url, Request(staleSource, "needs_changes")));
        Check(concurrent.Count(r => r.StatusCode == HttpStatusCode.OK) == 1 && concurrent.Count(r => r.StatusCode == HttpStatusCode.Conflict) == 1,
            "Competing reviews overwrote each other instead of serializing by expected review token.");
        foreach (var response in concurrent) response.Dispose();
        var current = await ReadAsync<DepthChartReviewResponse>(client, url);
        var pending = await SaveAsync(client, url, Request(current, "pending"));
        Check(pending.Status == "pending" && !pending.IsStale && pending.ReviewedAt is null, "Explicitly reopening review should be current pending state.");

        await using (var scope = services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
            Check(await db.TeamDepthChartReviews.CountAsync(r => r.TeamSeasonId == teamId) == 4, "Conflicted reviews leaked writes or valid review history was lost.");
            Check(await db.TeamDepthChartReviews.CountAsync(r => r.TeamSeasonId == missingId) == 0, "Missing chart approval leaked a review row.");
            var foreign = await db.TeamDepthCharts.SingleAsync(c => c.TeamSeasonId == secondSeasonTeam);
            await using var transaction = await db.Database.BeginTransactionAsync();
            var rejected = false;
            try
            {
                await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO nba.team_depth_chart_reviews(team_season_id,source_version_id,status) VALUES({teamId},{foreign.CurrentVersionId},'reviewed')");
            }
            catch (PostgresException e) when (e.SqlState == "23503") { rejected = true; }
            await transaction.RollbackAsync();
            Check(rejected, "Database accepted a source version belonging to a different team.");
        }
    }

    private static SaveDepthChartReviewRequest Request(DepthChartReviewResponse review, string status) =>
        new(review.CurrentSourceVersionId!.Value, review.LayoutRevisionId, review.ReviewId, status);

    private static async Task<DepthChartReviewResponse> SaveAsync(HttpClient client, string url, SaveDepthChartReviewRequest request)
    {
        using var response = await client.PutAsJsonAsync(url, request);
        await StatusAsync(response, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<DepthChartReviewResponse>())!;
    }

    private static async Task<T> ReadAsync<T>(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        await StatusAsync(response, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task StatusAsync(HttpResponseMessage response, HttpStatusCode expected) =>
        Check(response.StatusCode == expected, $"Expected HTTP {(int)expected}, received {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");

    private static async Task<(long, long, long)> SeedAsync(NbaDbContext db)
    {
        var firstSeason = new Season { StartYear = 2022, EndYear = 2023, Label = "2022-23" };
        var secondSeason = new Season { StartYear = 2023, EndYear = 2024, Label = "2023-24" };
        var firstFranchise = new Franchise { Name = "Review A" }; var secondFranchise = new Franchise { Name = "Review B" };
        var run = new ScrapeRun { Mode = "manual", JobType = ScrapeJobTypes.DepthCharts, ParserVersion = "review-seed", Status = "succeeded" };
        var player = new Player { BrefPlayerId = "reviewseed01", FullName = "Review player" };
        db.AddRange(firstSeason, secondSeason, firstFranchise, secondFranchise, run, player); await db.SaveChangesAsync();
        var teams = new[]
        {
            new TeamSeason { SeasonId = firstSeason.SeasonId, FranchiseId = firstFranchise.FranchiseId, Name = "Review A 2023", BrefCode = "RVA" },
            new TeamSeason { SeasonId = firstSeason.SeasonId, FranchiseId = secondFranchise.FranchiseId, Name = "Review B 2023", BrefCode = "RVB" },
            new TeamSeason { SeasonId = secondSeason.SeasonId, FranchiseId = firstFranchise.FranchiseId, Name = "Review A 2024", BrefCode = "RVA" }
        };
        var source = new SourceSnapshot { RunId = run.RunId, ParserVersion = run.ParserVersion, Url = "https://www.basketball-reference.com/review-seed" };
        db.AddRange(teams); db.Add(source); await db.SaveChangesAsync();
        foreach (var team in new[] { teams[0], teams[2] })
        {
            var game = new Game { SeasonId = team.SeasonId, GameDate = new(2023, 1, 1), GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true };
            var version = new TeamDepthChartVersion { TeamSeasonId = team.TeamSeasonId, SourceSnapshotId = source.SnapshotId,
                ParserVersion = run.ParserVersion, ContentSha256 = new string('a', 64) };
            db.AddRange(game, version); await db.SaveChangesAsync();
            db.AddRange(new GameScope { GameId = game.GameId, ScopeNo = 0 },
                new GameTeam { GameId = game.GameId, SeasonId = team.SeasonId, TeamSeasonId = team.TeamSeasonId, Side = "home" });
            await db.SaveChangesAsync();
            db.AddRange(new TeamBoxScore { GameId = game.GameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = 0, SourceSnapshotId = source.SnapshotId },
                new TeamDepthChart { TeamSeasonId = team.TeamSeasonId, CurrentVersionId = version.VersionId, LastSuccessfulSnapshotId = source.SnapshotId },
                new TeamDepthChartEntry { VersionId = version.VersionId, PositionCode = "PG", SourceOrder = 1, PlayerId = player.PlayerId,
                    SourcePlayerName = player.FullName, PositionRaw = "PG" });
            await db.SaveChangesAsync();
        }
        return (teams[0].TeamSeasonId, teams[1].TeamSeasonId, teams[2].TeamSeasonId);
    }

    private static void Check(bool condition, string message) { checks++; if (!condition) throw new InvalidOperationException(message); }
}

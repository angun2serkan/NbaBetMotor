using System.Net;
using System.Net.Http.Json;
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
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class DepthChartLayoutVerification
{
    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        Check(settings.Database?.StartsWith("nba_scrape_workflow_test_") == true, "An isolated database is required.");
        var name = "nba_scrape_workflow_test_layout_" + Guid.NewGuid().ToString("N")[..12];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        try
        {
            var state = new SourceState();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            { ApplicationName = typeof(DepthChartLayoutsController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
            builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = settings.ConnectionString });
            builder.Services.AddInfrastructure(builder.Configuration); builder.Services.AddApplication();
            builder.Services.AddSingleton(state);
            builder.Services.AddScoped<ISourceDocumentService>(provider => new Documents(provider.GetRequiredService<NbaDbContext>(), state));
            builder.Services.AddSingleton<ITeamCatalogHtmlParser>(new Catalog()); builder.Services.AddSingleton<IDepthChartHtmlParser>(new Chart());
            builder.Services.AddControllers().AddApplicationPart(typeof(DepthChartLayoutsController).Assembly);
            await using var app = builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>(); app.MapControllers();
            long teamId, emptyId;
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>(); await db.Database.MigrateAsync();
                (teamId, emptyId) = await SeedAsync(db);
            }
            await RefreshSourceAsync(app.Services, state, "A");
            await VerifyLayoutsAsync(app.Services, state, teamId, emptyId);
            await app.StartAsync();
            using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
            await VerifyApiAsync(client, teamId);
            await app.StopAsync();
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine("Depth chart layout workflow/API verification passed: stable source cards, copies/deletions, duplicate players, source preservation, atomic history, concurrent conflicts and reset following re-scrapes.");
    }

    private static async Task<(long TeamId, long EmptyId)> SeedAsync(NbaDbContext db)
    {
        var season = new Season { StartYear = 2026, EndYear = 2027, Label = "2026-27" };
        var bos = new Franchise { Name = "Boston Celtics" }; var lal = new Franchise { Name = "Los Angeles Lakers" };
        var run = new ScrapeRun { Mode = "manual", ParserVersion = "layout-seed", Status = "succeeded" };
        db.AddRange(season, bos, lal, run); await db.SaveChangesAsync();
        var team = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = bos.FranchiseId, BrefCode = "BOS", Name = bos.Name };
        var empty = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = lal.FranchiseId, BrefCode = "LAL", Name = lal.Name };
        var game = new Game { SeasonId = season.SeasonId, GameDate = new(2026, 10, 20), GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true };
        var source = new SourceSnapshot { RunId = run.RunId, Url = "https://www.basketball-reference.com/layout-seed", ParserVersion = run.ParserVersion };
        db.AddRange(team, empty, game, source); await db.SaveChangesAsync();
        db.GameTeams.Add(new GameTeam { GameId = game.GameId, SeasonId = season.SeasonId, TeamSeasonId = team.TeamSeasonId, Side = "home" });
        db.GameScopes.Add(new GameScope { GameId = game.GameId, ScopeNo = 0 }); await db.SaveChangesAsync();
        db.TeamBoxScores.Add(new TeamBoxScore { GameId = game.GameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = 0, SourceSnapshotId = source.SnapshotId });
        await db.SaveChangesAsync(); return (team.TeamSeasonId, empty.TeamSeasonId);
    }

    private static async Task RefreshSourceAsync(IServiceProvider services, SourceState state, string body)
    {
        state.Body = body;
        await using var scope = services.CreateAsyncScope(); var source = scope.ServiceProvider.GetRequiredService<IDepthChartService>();
        var runId = await source.StartAsync(new([2027], true)); await source.ExecuteAsync(runId); await source.CompleteAsync(runId);
        Check((await source.GetRunAsync(runId))!.Status == "succeeded", "Fixture source refresh failed.");
    }

    private static async Task VerifyLayoutsAsync(IServiceProvider services, SourceState state, long teamId, long emptyId)
    {
        await using var scope = services.CreateAsyncScope();
        var layouts = scope.ServiceProvider.GetRequiredService<IDepthChartLayoutService>();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        var initial = await layouts.GetAsync(teamId); var repeated = await layouts.GetAsync(teamId);
        Check(initial is { Mode: "source", LayoutRevisionId: null } && initial.Cards.Count == 3
            && initial.Cards.Select(card => card.CardId).SequenceEqual(repeated.Cards.Select(card => card.CardId)), "Source card identity changed between reads.");
        var first = initial.Cards.First(card => card.PositionCode == "PG" && card.Order == 1);
        var second = initial.Cards.Single(card => card.PositionCode == "PG" && card.Order == 2);
        Check(initial.Cards.Count(card => card.PlayerId == first.PlayerId) == 2
            && initial.Cards.Where(card => card.PlayerId == first.PlayerId).Select(card => card.CardId).Distinct().Count() == 2,
            "The same source player in separate positions was collapsed into one card.");
        var sourceA = initial.CurrentSourceVersionId;
        var immutableSource = JsonSerializer.Serialize(await db.TeamDepthChartEntries.Where(entry => entry.VersionId == sourceA).OrderBy(entry => entry.PositionCode).ThenBy(entry => entry.SourceOrder).ToArrayAsync());
        var copyId = Guid.NewGuid(); var copy2Id = Guid.NewGuid();
        var placements = initial.Cards.Select(card => card.CardId == second.CardId
                ? new DepthChartLayoutPlacement(card.CardId, card.PlayerId, "C", 1) : Placement(card))
            .Concat([new(copyId, first.PlayerId, "PG", 2), new(copy2Id, first.PlayerId, "PG", 3)]).ToArray();
        var manual = await layouts.SaveAsync(teamId, new(null, sourceA, sourceA, placements));
        Check(manual is { Mode: "manual", NewSourceAvailable: false } && manual.Cards.Count == 5
            && manual.Cards.Count(card => card.PlayerId == first.PlayerId && card.PositionCode == "PG") == 3
            && manual.SourceCards.Count == 3, "Copying the same player within one position was rejected or changed the source chart.");
        Check((await layouts.GetAsync(teamId)).Cards.Select(card => card.CardId).SequenceEqual(manual.Cards.Select(card => card.CardId)), "Manual card identities did not survive a reload.");
        var empty = await layouts.GetAsync(emptyId);
        Check(empty.Cards.Count == 0 && (await layouts.SaveAsync(emptyId, new(null, empty.CurrentSourceVersionId, empty.BaseSourceVersionId, []))).Mode == "manual", "A validated empty source/manual chart was rejected.");
        var beforeInvalid = await db.TeamDepthChartLayoutRevisions.CountAsync();
        foreach (var invalid in new IReadOnlyList<DepthChartLayoutPlacement>[]
        {
            [Placement(first), Placement(first)], [new(first.CardId, first.PlayerId, "PG", 2)],
            [new(Guid.NewGuid(), long.MaxValue, "PG", 1)], [new(first.CardId, second.PlayerId, "PG", 1)],
            [new(copyId, second.PlayerId, "PG", 1)], [new(Guid.Empty, first.PlayerId, "PG", 1)],
            Enumerable.Range(1, 501).Select(order => new DepthChartLayoutPlacement(Guid.NewGuid(), first.PlayerId, "PG", order)).ToArray()
        }) await RejectAsync<DepthChartLayoutValidationException>(() => layouts.SaveAsync(teamId, new(manual.LayoutRevisionId, sourceA, sourceA, invalid)));
        Check(await db.TeamDepthChartLayoutRevisions.CountAsync() == beforeInvalid, "Invalid placements created partial history.");
        await RejectAsync<DepthChartLayoutConflictException>(() => layouts.SaveAsync(teamId, new(null, sourceA, sourceA, placements)));
        await RejectAsync<DepthChartLayoutConflictException>(() => layouts.ResetAsync(teamId, new(null, sourceA)));
        var deleted = await layouts.SaveAsync(teamId, new(manual.LayoutRevisionId, sourceA, sourceA, []));
        Check(deleted is { Mode: "manual", Cards.Count: 0 }
            && await db.TeamDepthChartLayoutEntries.CountAsync(entry => entry.RevisionId == manual.LayoutRevisionId) == 5, "Delete-all discarded its previous immutable layout or fell back to source.");
        var reset = await layouts.ResetAsync(teamId, new(deleted.LayoutRevisionId, sourceA));
        Check(reset is { Mode: "source", Cards.Count: 3 } && reset.LayoutRevisionId is not null
            && reset.LayoutRevisionId != deleted.LayoutRevisionId, "Reset cleared the concurrency token or failed to restore source mode.");
        await RejectAsync<DepthChartLayoutConflictException>(() => layouts.SaveAsync(teamId, new(manual.LayoutRevisionId, sourceA, sourceA, placements)));

        await RefreshSourceAsync(services, state, "B");
        var afterResetRefresh = await layouts.GetAsync(teamId);
        Check(afterResetRefresh.Mode == "source" && afterResetRefresh.LayoutRevisionId == reset.LayoutRevisionId
            && afterResetRefresh.CurrentSourceVersionId != sourceA && afterResetRefresh.BaseSourceVersionId == afterResetRefresh.CurrentSourceVersionId
            && afterResetRefresh.Cards.Count == 2, "A reset revision pinned the old source instead of following re-scrapes.");
        await RejectAsync<DepthChartLayoutConflictException>(() => layouts.ResetAsync(teamId, new(reset.LayoutRevisionId, sourceA)));
        var sourceB = afterResetRefresh.CurrentSourceVersionId;
        manual = await layouts.SaveAsync(teamId, new(reset.LayoutRevisionId, sourceB, sourceB, afterResetRefresh.Cards.Select(Placement).ToArray()));
        await RefreshSourceAsync(services, state, "C");
        var pinned = await layouts.GetAsync(teamId);
        Check(pinned.Mode == "manual" && pinned.NewSourceAvailable && pinned.LayoutRevisionId == manual.LayoutRevisionId
            && pinned.BaseSourceVersionId == sourceB && pinned.Cards.Count == 2 && pinned.SourceCards.Count == 1,
            "A source refresh overwrote the manual head/base or hid the new-source indication.");
        var latestPlayer = pinned.SourceCards.Single();
        await RejectAsync<DepthChartLayoutValidationException>(() => layouts.SaveAsync(teamId,
            new(pinned.LayoutRevisionId, pinned.CurrentSourceVersionId, sourceB, [new(copyId, latestPlayer.PlayerId, "PG", 1)])));
        await RejectAsync<DepthChartLayoutValidationException>(() => layouts.SaveAsync(teamId,
            new(pinned.LayoutRevisionId, pinned.CurrentSourceVersionId, sourceA, [])));
        var changedBase = await layouts.SaveAsync(teamId, new(pinned.LayoutRevisionId, pinned.CurrentSourceVersionId,
            pinned.CurrentSourceVersionId, pinned.SourceCards.Select(Placement).ToArray()));
        reset = await layouts.ResetAsync(teamId, new(changedBase.LayoutRevisionId, changedBase.CurrentSourceVersionId));
        await RefreshSourceAsync(services, state, "A");
        var returned = await layouts.GetAsync(teamId);
        Check(returned.Mode == "source" && returned.LayoutRevisionId == reset.LayoutRevisionId && returned.CurrentSourceVersionId == sourceA,
            "A-B-C-A source reuse changed/reset the layout head or failed to follow source mode.");
        Check(JsonSerializer.Serialize(await db.TeamDepthChartEntries.Where(entry => entry.VersionId == sourceA).OrderBy(entry => entry.PositionCode).ThenBy(entry => entry.SourceOrder).ToArrayAsync()) == immutableSource,
            "Manual save/reset changed immutable source statistics or ordering.");

        var successes = await Task.WhenAll(ConcurrentSaveAsync(), ConcurrentSaveAsync());
        Check(successes.Count(success => success) == 1, "Concurrent writers did not serialize into one save and one conflict.");
        async Task<bool> ConcurrentSaveAsync()
        {
            await using var writer = services.CreateAsyncScope();
            try { await writer.ServiceProvider.GetRequiredService<IDepthChartLayoutService>().SaveAsync(teamId,
                new(returned.LayoutRevisionId, sourceA, sourceA, returned.Cards.Select(Placement).ToArray())); return true; }
            catch (DepthChartLayoutConflictException) { return false; }
        }
        var stable = await layouts.GetAsync(teamId);
        var revisionCount = await db.TeamDepthChartLayoutRevisions.CountAsync();
        var rejectedId = Guid.NewGuid();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION nba.reject_layout_fixture() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'fixture atomic rollback'; RETURN NEW; END; $$;
            CREATE TRIGGER layout_fixture BEFORE INSERT ON nba.team_depth_chart_layout_entries FOR EACH ROW EXECUTE FUNCTION nba.reject_layout_fixture();
            """);
        await RejectAsync<DbUpdateException>(() => layouts.SaveAsync(teamId, new(stable.LayoutRevisionId, sourceA, sourceA,
            [new(rejectedId, first.PlayerId, "PG", 1)])));
        Check(await db.TeamDepthChartLayoutRevisions.CountAsync() == revisionCount
            && (await layouts.GetAsync(teamId)).LayoutRevisionId == stable.LayoutRevisionId, "A failed entry insert committed its revision or current pointer.");
        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER layout_fixture ON nba.team_depth_chart_layout_entries; DROP FUNCTION nba.reject_layout_fixture();");
    }

    private static async Task VerifyApiAsync(HttpClient client, long teamId)
    {
        var path = $"/api/depth-charts/teams/{teamId}/layout";
        using var response = await client.GetAsync(path); var text = await response.Content.ReadAsStringAsync();
        Check(response.IsSuccessStatusCode && !text.Contains("minutesPlayed") && !text.Contains("pointsPerGame") && !text.Contains("sourceStatsRaw"), "The layout API returned source statistic fields.");
        var current = JsonSerializer.Deserialize<DepthChartLayoutResponse>(text, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        using var invalid = await client.PutAsJsonAsync(path, new SaveDepthChartLayoutRequest(current.LayoutRevisionId,
            current.CurrentSourceVersionId, current.BaseSourceVersionId, [new(Guid.Empty, current.Cards[0].PlayerId, "PG", 1)]));
        Check(invalid.StatusCode == HttpStatusCode.BadRequest && (await invalid.Content.ReadAsStringAsync()).Contains("Invalid depth chart layout"), "Invalid placements did not return the stable HTTP 400 title.");
        using var conflict = await client.PostAsJsonAsync(path + "/reset", new ResetDepthChartLayoutRequest(null, current.CurrentSourceVersionId));
        Check(conflict.StatusCode == HttpStatusCode.Conflict && (await conflict.Content.ReadAsStringAsync()).Contains("Depth chart layout changed"), "A stale layout reset did not return the stable HTTP 409 title.");
        using var missing = await client.GetAsync("/api/depth-charts/teams/9223372036854775807/layout");
        Check(missing.StatusCode == HttpStatusCode.NotFound, "An unknown layout did not return HTTP 404.");
    }

    private static DepthChartLayoutPlacement Placement(DepthChartLayoutCard card) => new(card.CardId, card.PlayerId, card.PositionCode, card.Order);
    private static async Task RejectAsync<T>(Func<Task> operation) where T : Exception
    { try { await operation(); } catch (T) { return; } throw new InvalidOperationException($"Expected {typeof(T).Name} was not thrown."); }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }

    private sealed class SourceState { public string Body { get; set; } = "A"; }
    private sealed class Catalog : ITeamCatalogHtmlParser
    {
        public string ParserVersion => "layout-catalog-v1";
        public ParsedTeamCatalog Parse(string html, Uri sourceUrl, short seasonEndYear) => new([
            new("BOS", "Boston Celtics", $"https://www.basketball-reference.com/teams/BOS/{seasonEndYear}.html", "Eastern"),
            new("LAL", "Los Angeles Lakers", $"https://www.basketball-reference.com/teams/LAL/{seasonEndYear}.html", "Western")], Hash("catalog"));
    }
    private sealed class Chart : IDepthChartHtmlParser
    {
        public string ParserVersion => "layout-source-v1";
        public ParsedDepthChart Parse(string html, Uri sourceUrl, short seasonEndYear, string brefCode, string teamName)
        {
            if (brefCode == "LAL") return new([], [], Hash("LAL-empty"));
            ParsedDepthChartEntry Entry(string id, string position, short order) => new(id, id, position, order, position, 10m, 1m, 0m, null, -0.2m, "preserved raw stats");
            return new(html switch
            {
                "A" => [Entry("layoutone01", "PG", 1), Entry("layouttwo01", "PG", 2), Entry("layoutone01", "SG", 1)],
                "B" => [Entry("layoutone01", "PG", 1), Entry("layoutthree01", "PF", 1)],
                _ => [Entry("layoutthree01", "C", 1)]
            }, [], Hash("BOS-" + html));
        }
    }
    private sealed class Documents(NbaDbContext db, SourceState state) : ISourceDocumentService
    {
        public Task<CapturedDocument> FetchAsync(ScrapeRunContext context, Uri url, CancellationToken cancellationToken = default) =>
            FetchAsync(new SourceCaptureContext(context.RunId, context.ParserVersion, ScrapeJobTypes.BoxScores), url, cancellationToken);
        public async Task<CapturedDocument> FetchAsync(SourceCaptureContext context, Uri url, CancellationToken cancellationToken = default)
        {
            var snapshot = new SourceSnapshot { RunId = context.RunId, Url = url.AbsoluteUri, ParserVersion = context.ParserVersion,
                HttpStatus = 200, BodySha256 = Hash(state.Body), RawHtmlPath = "/fixture/layout-source.html" };
            db.SourceSnapshots.Add(snapshot); await db.SaveChangesAsync(cancellationToken);
            return new(snapshot, Encoding.UTF8.GetBytes(state.Body));
        }
    }
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

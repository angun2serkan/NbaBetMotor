using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Reviews;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class DataReviewVerification
{
    public static async Task RunAsync(string connectionString)
    {
        Check(new NpgsqlConnectionStringBuilder(connectionString).Database?.StartsWith("nba_scrape_workflow_test_") == true, "An isolated database is required.");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ApplicationName = typeof(DataReviewsController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connectionString });
        builder.Services.AddInfrastructure(builder.Configuration); builder.Services.AddApplication();
        builder.Services.AddControllers().AddApplicationPart(typeof(DataReviewsController).Assembly);
        await using var app = builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>(); app.MapControllers(); await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        await using var scope = app.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var context = await services.GetRequiredService<IScrapeRunService>().StartAsync(new ScrapeRequest { SeasonEndYear = 2024, Mode = "manual" });
        var teamIds = new List<long>(); var playerIds = new List<long>();
        foreach (var code in new[] { "NYK", "BOS" })
        {
            var franchise = await services.GetRequiredService<IFranchiseRepository>().AddAsync(new Franchise { Name = "Review " + code });
            var team = await services.GetRequiredService<ITeamSeasonRepository>().UpsertAsync(new TeamSeason { SeasonId = context.SeasonId, FranchiseId = franchise.FranchiseId, BrefCode = code, Name = "Review " + code });
            teamIds.Add(team.TeamSeasonId);
            playerIds.Add((await services.GetRequiredService<IPlayerRepository>().UpsertAsync(new Player { BrefPlayerId = "review" + code.ToLower() + "01", FullName = "Review player " + code })).PlayerId);
        }
        var source = await services.GetRequiredService<ISourceSnapshotRepository>().AddAsync(new SourceSnapshot { RunId = context.RunId, Url = "https://www.basketball-reference.com/boxscores/202310250NYK.html", HttpStatus = 200, BodySha256 = new string('f', 64), RawHtmlPath = "/isolated/synthetic-review.html", ParserVersion = context.ParserVersion });
        var game = await services.GetRequiredService<IGameRepository>().AddAsync(new Game { SeasonId = context.SeasonId, BrefGameId = "202310250NYK", GameDate = new(2023, 10, 25), GameType = "regular_season", CountsTowardRegularSeason = true, SourceUrl = source.Url });
        var valid = GameWorkflowVerification.CreateBatch(context, game.GameId, teamIds[0], teamIds[1], playerIds[0], playerIds[1], source.SnapshotId, 0);
        valid.Game.BrefGameId = game.BrefGameId; valid.Game.GameDate = game.GameDate; valid.Game.SourceUrl = source.Url;
        foreach (var row in valid.TeamBoxScores.Where(x => x.ScopeNo > 0)) { row.Fgm = 12; row.Fga = 17; row.Fg3m = 0; row.Fg3a = 2; row.Ftm = row.Pts - 24; row.Fta = row.Ftm; }
        foreach (var full in valid.TeamBoxScores.Where(x => x.ScopeNo == 0))
            foreach (var field in new[] { "Fgm", "Fga", "Fg3m", "Fg3a", "Ftm", "Fta" }) typeof(TeamBoxScore).GetProperty(field)!.SetValue(full, valid.TeamBoxScores.Where(x => x.TeamSeasonId == full.TeamSeasonId && x.ScopeNo > 0).Sum(x => (int?)typeof(TeamBoxScore).GetProperty(field)!.GetValue(x)));
        foreach (var player in valid.PlayerBoxScores)
        {
            var team = valid.TeamBoxScores.Single(x => x.TeamSeasonId == player.TeamSeasonId && x.ScopeNo == player.ScopeNo);
            foreach (var field in new[] { "Fgm", "Fga", "Fg3m", "Fg3a", "Ftm", "Fta" }) typeof(PlayerBoxScore).GetProperty(field)!.SetValue(player, typeof(TeamBoxScore).GetProperty(field)!.GetValue(team));
        }
        // Known baselines for the UI's explicit player + team + game delta edits.
        foreach (var row in valid.TeamBoxScores) { row.Ast = row.ScopeNo == 0 ? 4 : 1; row.Tov = row.ScopeNo == 0 ? 14 : 3; }
        foreach (var row in valid.PlayerBoxScores) { row.Ast = row.ScopeNo == 0 ? 4 : 1; row.Tov = row.ScopeNo == 0 ? 12 : 3; }
        var importer = services.GetRequiredService<IGameImportService>(); await importer.ImportAsync(context, valid);
        var db = services.GetRequiredService<NbaDbContext>(); var oldFacts = ReviewRules.Serialize(await db.TeamBoxScores.Where(x => x.GameId == game.GameId).ToArrayAsync());
        var bad = ReviewRules.Clone(valid); bad.TeamBoxScores.Single(x => x.TeamSeasonId == teamIds[0] && x.ScopeNo == 1).Pts = 28;
        bad.TeamBoxScores.Single(x => x.TeamSeasonId == teamIds[0] && x.ScopeNo == 1).Fgm = 13; bad.TeamBoxScores.Single(x => x.TeamSeasonId == teamIds[0] && x.ScopeNo == 1).Fg3m = 1;
        bad.PlayerBoxScores.Single(x => x.PlayerId == playerIds[0] && x.ScopeNo == 1).Pts = 28; bad.PlayerBoxScores.Single(x => x.PlayerId == playerIds[0] && x.ScopeNo == 1).Fgm = 13; bad.PlayerBoxScores.Single(x => x.PlayerId == playerIds[0] && x.ScopeNo == 1).Fg3m = 1;
        var tracking = services.GetRequiredService<IScrapeRunGameRepository>();
        await tracking.RegisterAsync([new ScrapeRunGame
        {
            RunId = context.RunId,
            GameKey = game.BrefGameId!,
            BrefGameId = game.BrefGameId,
            GameDate = game.GameDate,
            AwayTeam = "Review BOS",
            HomeTeam = "Review NYK",
            AwayBrefCode = "BOS",
            HomeBrefCode = "NYK"
        }]);
        await tracking.SetStateAsync(context.RunId, game.BrefGameId!, "processing"); bad.TrackingRunId = context.RunId; bad.TrackingGameKey = game.BrefGameId;
        await importer.ImportAsync(context, bad);
        Check((await tracking.GetSummaryAsync(context.RunId)).NeedsReview == 1, "Review was not distinguished from a failed scrape.");
        Check(ReviewRules.Serialize(await db.TeamBoxScores.IgnoreQueryFilters().Where(x => x.GameId == game.GameId).ToArrayAsync()) == oldFacts, "Quarantine changed existing facts.");
        Check(!await db.TeamBoxScores.AnyAsync(x => x.GameId == game.GameId), "Pending facts leaked through EF queries.");
        Check((await db.TeamGameBoxscore.Where(x => x.GameId == game.GameId).ToArrayAsync()).All(x => x.Pts is null), "Pending facts leaked into analytical views.");
        var reviews = services.GetRequiredService<IDataReviewRepository>(); var review = (await reviews.GetCurrentAsync(game.GameId, default))!;
        Check((await services.GetRequiredService<IGameCompletionRepository>().GetBySeasonAsync(context.SeasonId)).Single(x => x.GameId == game.GameId).NeedsReview, "A known review would be downloaded repeatedly.");
        var page = await client.GetFromJsonAsync<ReviewPage>("/api/data-reviews?seasonEndYear=2024&team=NYK&status=pending");
        Check(page?.Items.Count == 1 && page.Total == 1, "Review filters or pagination failed.");
        Check((await client.GetFromJsonAsync<ReviewPage>("/api/data-reviews?team=missing"))!.Total == 0, "Team filter ignored.");
        var detail = (await client.GetFromJsonAsync<ReviewDetail>($"/api/data-reviews/{review.ReviewId}"))!;
        Check(detail.Issues.Any(x => x.Code == "line_score" && x.Expected == 25 && x.Actual == 28), "Original source disagreement was not preserved.");
        if (Environment.GetEnvironmentVariable("NBA_REVIEW_QA_DIRECTORY") is { } qaDir)
        { Directory.CreateDirectory(qaDir); await File.WriteAllTextAsync(Path.Combine(qaDir, "pending.json"), ReviewRules.Serialize(detail)); await File.WriteAllTextAsync(Path.Combine(qaDir, "page.json"), ReviewRules.Serialize(page)); }
        var edits = new List<ReviewEdit>();
        foreach (var player in new long?[] { null, playerIds[0] }) foreach (var (field, value) in new[] { ("pts", 25), ("fgm", 12), ("fg3m", 0) }) edits.Add(new(teamIds[0], player, 1, field, value));
        // The UI already propagates each +1 delta. The API must store these final values
        // exactly once and preserve the two unattributed game turnovers.
        foreach (var player in new long?[] { null, playerIds[0] })
        {
            edits.Add(new(teamIds[0], player, 1, "ast", 2)); edits.Add(new(teamIds[0], player, 0, "ast", 5));
            edits.Add(new(teamIds[0], player, 1, "tov", 4)); edits.Add(new(teamIds[0], player, 0, "tov", player is null ? 15 : 13));
        }
        var request = new ReviewRequest(review.Version, edits, "Synthetic reviewed correction", "Test reviewer");
        using (var invalid = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/approve", request with { Edits = [] })) Check(invalid.StatusCode == HttpStatusCode.BadRequest, "Unresolved contradictions were approved.");
        using (var invalid = await client.PutAsJsonAsync($"/api/data-reviews/{review.ReviewId}/draft", request with { Edits = [new(teamIds[0], null, 1, "gameId", 1)] })) Check(invalid.StatusCode == HttpStatusCode.BadRequest, "Identity fields were editable.");
        using (var missingChecks = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/approve", request))
            Check(missingChecks.StatusCode == HttpStatusCode.BadRequest, "Corrected statistics were approved without explicit checks.");
        var correctedDraft = ReviewRules.Apply(detail.Source, edits);
        var items = ReviewChecklist.Build(detail.Source, detail.Issues, correctedDraft, []);
        Check(items.Count == detail.Checklist.Count && items.All(x => x.Resolved), "Resolved issues disappeared from the checklist.");
        var allChecks = items.Select(x => new ReviewCheck(x.Key, x.Evidence)).ToArray();
        using (var partialChecks = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/approve", request with { Checks = allChecks.Skip(1).ToArray() }))
            Check(partialChecks.StatusCode == HttpStatusCode.BadRequest, "Partial checklist was approved.");
        using (var forged = await client.PutAsJsonAsync($"/api/data-reviews/{review.ReviewId}/draft", request with { Checks = [new("unknown", "[]")] }))
            Check(forged.StatusCode == HttpStatusCode.BadRequest, "Unknown checklist key was accepted.");
        using (var duplicate = await client.PutAsJsonAsync($"/api/data-reviews/{review.ReviewId}/draft", request with { Checks = [allChecks[0], allChecks[0]] }))
            Check(duplicate.StatusCode == HttpStatusCode.BadRequest, "Duplicate checklist key was accepted.");
        using (var staleValues = await client.PutAsJsonAsync($"/api/data-reviews/{review.ReviewId}/draft", request with { Edits = [], Checks = allChecks }))
            Check(staleValues.StatusCode == HttpStatusCode.BadRequest, "Checks survived changed statistics.");
        request = request with { Checks = allChecks };
        using (var saved = await client.PutAsJsonAsync($"/api/data-reviews/{review.ReviewId}/draft", request)) { Check(saved.IsSuccessStatusCode, "Draft failed."); detail = (await saved.Content.ReadFromJsonAsync<ReviewDetail>())!; }
        Check(!await db.TeamBoxScores.AnyAsync(x => x.GameId == game.GameId), "Draft published facts.");
        Check(detail.Checklist.All(x => x.Checked && x.Resolved), "Draft checks did not persist after reloading.");
        Check(detail.Draft.TeamBoxScores.Single(x => x.TeamSeasonId == teamIds[0] && x.ScopeNo == 0).Ast == 5
            && detail.Draft.PlayerBoxScores.Single(x => x.PlayerId == playerIds[0] && x.ScopeNo == 0).Tov == 13,
            "Propagated totals were lost or applied twice when saving/reloading a draft.");
        using (var stale = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/approve", request)) Check(stale.StatusCode == HttpStatusCode.Conflict, "Stale draft overwrote a newer revision.");
        // A saved draft resets persistently under the same game lock, with stale clients rejected.
        var savedVersion = detail.Summary.Version;
        var originalCase = (await reviews.GetCurrentAsync(game.GameId, default))!;
        var originalCaseEvidence = new { originalCase.SourceJson, originalCase.SourceFingerprint, originalCase.SourceSnapshotId, originalCase.IssuesJson, originalCase.KeepsApprovedData };
        using (var staleReset = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/reset", new { version = savedVersion - 1 }))
            Check(staleReset.StatusCode == HttpStatusCode.Conflict, "A stale reset discarded a newer draft.");
        Check((await reviews.GetCurrentAsync(game.GameId, default))!.DraftJson == originalCase.DraftJson, "Rejected reset modified the saved draft.");
        // A failed database write cannot partially clear the draft.
        await Sql(connectionString, "CREATE FUNCTION nba.review_reset_test_fail() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'isolated reset rollback'; END $$; CREATE TRIGGER review_reset_test_fail BEFORE UPDATE ON nba.data_review_cases FOR EACH ROW WHEN (NEW.status = 'pending') EXECUTE FUNCTION nba.review_reset_test_fail();");
        try { using var failedReset = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/reset", new { version = savedVersion }); Check(failedReset.StatusCode == HttpStatusCode.ServiceUnavailable, "Reset rollback probe did not fail."); }
        finally { await Sql(connectionString, "DROP TRIGGER review_reset_test_fail ON nba.data_review_cases; DROP FUNCTION nba.review_reset_test_fail();"); }
        Check(ReviewRules.Serialize(await reviews.GetCurrentAsync(game.GameId, default)) == ReviewRules.Serialize(originalCase), "Failed reset changed review state.");
        using (var reset = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/reset", new { version = savedVersion }))
        { Check(reset.IsSuccessStatusCode, "Saved draft reset failed."); detail = (await reset.Content.ReadFromJsonAsync<ReviewDetail>())!; }
        Check(detail.Summary.Status == "pending" && detail.Summary.Version == savedVersion + 1 && detail.Edits.Count == 0
            && detail.Checklist.All(x => !x.Checked) && detail.Reason == "" && detail.Reviewer == ""
            && ReviewRules.Serialize(detail.Draft) == ReviewRules.Serialize(detail.Source), "Reset did not restore source values and clear checks/metadata.");
        var resetCase = (await reviews.GetCurrentAsync(game.GameId, default))!;
        Check(resetCase.DraftJson == "[]" && resetCase.ConfirmedChecksJson == "[]"
            && ReviewRules.Serialize(originalCaseEvidence) == ReviewRules.Serialize(new { resetCase.SourceJson, resetCase.SourceFingerprint, resetCase.SourceSnapshotId, resetCase.IssuesJson, resetCase.KeepsApprovedData }), "Reset changed immutable evidence or retained discarded edits.");
        Check(ReviewRules.Serialize(await db.TeamBoxScores.IgnoreQueryFilters().Where(x => x.GameId == game.GameId).ToArrayAsync()) == oldFacts
            && !await db.TeamBoxScores.AnyAsync(x => x.GameId == game.GameId)
            && (await tracking.GetSummaryAsync(context.RunId)).NeedsReview == 1
            && (await reviews.HistoryAsync(game.GameId, default)).Count == 0, "Reset changed facts, review tracking or approval history.");
        detail = (await client.GetFromJsonAsync<ReviewDetail>($"/api/data-reviews/{review.ReviewId}"))!;
        Check(detail.Edits.Count == 0 && detail.Summary.Status == "pending", "Reset did not persist when reloading.");
        using (var staleSave = await client.PutAsJsonAsync($"/api/data-reviews/{review.ReviewId}/draft", request with { Version = savedVersion }))
            Check(staleSave.StatusCode == HttpStatusCode.Conflict, "A pre-reset client restored the discarded draft.");
        using (var repeatedReset = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/reset", new { version = savedVersion }))
            Check(repeatedReset.StatusCode == HttpStatusCode.Conflict, "An old reset was applied twice.");
        using (var missingReset = await client.PostAsJsonAsync("/api/data-reviews/9223372036854775807/reset", new { version = 1 }))
            Check(missingReset.StatusCode == HttpStatusCode.NotFound, "Unknown reset did not return 404.");
        request = request with { Version = detail.Summary.Version };
        using (var savedAgain = await client.PutAsJsonAsync($"/api/data-reviews/{review.ReviewId}/draft", request))
        { Check(savedAgain.IsSuccessStatusCode, "Editing after reset failed."); detail = (await savedAgain.Content.ReadFromJsonAsync<ReviewDetail>())!; }
        request = request with { Version = detail.Summary.Version };
        await importer.ImportAsync(context, ReviewRules.Clone(bad));
        Check(ReviewRules.Read<ReviewCheck[]>((await reviews.GetCurrentAsync(game.GameId, default))!.ConfirmedChecksJson).Length == allChecks.Length, "Repeated scrape reset confirmed checks.");
        Check((await reviews.GetCurrentAsync(game.GameId, default))!.Version == request.Version, "Repeat source reset a draft.");
        // Force a failure after review-state update; both state and audit must roll back.
        await Sql(connectionString, "CREATE FUNCTION nba.review_test_fail() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'isolated review rollback'; END $$; CREATE TRIGGER review_test_fail BEFORE INSERT ON nba.data_review_changes FOR EACH ROW EXECUTE FUNCTION nba.review_test_fail();");
        try { using var failed = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/approve", request); Check(failed.StatusCode == HttpStatusCode.ServiceUnavailable, "Failure probe did not run."); }
        finally { await Sql(connectionString, "DROP TRIGGER review_test_fail ON nba.data_review_changes; DROP FUNCTION nba.review_test_fail();"); }
        Check((await reviews.GetCurrentAsync(game.GameId, default))!.Status == "draft" && (await reviews.HistoryAsync(game.GameId, default)).Count == 0, "Failed approval committed state/audit.");
        using (var approved = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/approve", request)) { Check(approved.IsSuccessStatusCode, "A valid correction did not publish."); detail = (await approved.Content.ReadFromJsonAsync<ReviewDetail>())!; }
        Check((await db.TeamBoxScores.SingleAsync(x => x.GameId == game.GameId && x.TeamSeasonId == teamIds[0] && x.ScopeNo == 1)).Pts == 25, "Approved facts are incorrect.");
        Check(!await db.PlayerBoxScoreAdvanced.AnyAsync(x => x.GameId == game.GameId) && !await db.TeamBoxScoreAdvanced.AnyAsync(x => x.GameId == game.GameId), "Stale advanced data survived a manual correction.");
        Check((await db.TeamBoxScores.SingleAsync(x => x.GameId == game.GameId && x.TeamSeasonId == teamIds[0] && x.ScopeNo == 0)).Tov == 15
            && (await db.PlayerBoxScores.SingleAsync(x => x.GameId == game.GameId && x.PlayerId == playerIds[0] && x.ScopeNo == 0)).Tov == 13
            && (await db.TeamBoxScores.SingleAsync(x => x.GameId == game.GameId && x.TeamSeasonId == teamIds[0] && x.ScopeNo == 1)).Ast == 2,
            "Approval changed explicit propagated totals or removed unattributed turnovers.");
        Check((await tracking.GetSummaryAsync(context.RunId)).NeedsReview == 0 && (await tracking.GetSummaryAsync(context.RunId)).Saved == 1, "Approval did not move the tracked game to saved.");
        await services.GetRequiredService<IPlayerBoxScoreAdvancedRepository>().UpsertAsync(valid.PlayerAdvanced.First());
        Check(!await db.PlayerBoxScoreAdvanced.AnyAsync(x => x.GameId == game.GameId), "Retained advanced data leaked through EF after manual correction.");
        Check((await db.PlayerGameBoxscore.Where(x => x.GameId == game.GameId).ToArrayAsync()).All(x => x.SourceBpm is null), "Retained advanced data leaked into analytical views.");
        Check(detail.Source.TeamBoxScores.Single(x => x.TeamSeasonId == teamIds[0] && x.ScopeNo == 1).Pts == 28 && detail.History.Count == 1 && ReviewRules.Read<JsonElement[]>(detail.History[0].ChangesJson).Length == 14, "Evidence or approval audit was lost.");
        await importer.ImportAsync(context, ReviewRules.Clone(bad));
        Check((await db.TeamBoxScores.SingleAsync(x => x.GameId == game.GameId && x.TeamSeasonId == teamIds[0] && x.ScopeNo == 1)).Pts == 25, "Re-scrape overwrote a manual correction.");
        using (var approvedReset = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/reset", new { version = detail.Summary.Version }))
            Check(approvedReset.StatusCode == HttpStatusCode.Conflict, "Reset modified an approved review.");
        using (var reopened = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/reopen", new { version = detail.Summary.Version })) { Check(reopened.IsSuccessStatusCode, "New revision failed."); detail = (await reopened.Content.ReadFromJsonAsync<ReviewDetail>())!; }
        Check(await db.TeamBoxScores.AnyAsync(x => x.GameId == game.GameId), "New draft hid existing approved facts.");
        Check(detail.Checklist.All(x => !x.Checked), "New correction revision reused a previous human signoff.");
        var approvedFacts = ReviewRules.Serialize(await db.TeamBoxScores.Where(x => x.GameId == game.GameId).ToArrayAsync());
        var approvalHistory = ReviewRules.Serialize(await reviews.HistoryAsync(game.GameId, default));
        using (var supersededReset = await client.PostAsJsonAsync($"/api/data-reviews/{review.ReviewId}/reset", new { version = detail.Summary.Version }))
            Check(supersededReset.StatusCode == HttpStatusCode.Conflict, "Reset modified a non-current review.");
        using (var reopenedReset = await client.PostAsJsonAsync($"/api/data-reviews/{detail.Summary.ReviewId}/reset", new { version = detail.Summary.Version }))
        { Check(reopenedReset.IsSuccessStatusCode, "Reopened draft reset failed."); detail = (await reopenedReset.Content.ReadFromJsonAsync<ReviewDetail>())!; }
        Check(detail.Edits.Count == 0 && detail.Summary.Status == "pending"
            && (await reviews.GetCurrentAsync(game.GameId, default))!.KeepsApprovedData
            && ReviewRules.Serialize(await db.TeamBoxScores.Where(x => x.GameId == game.GameId).ToArrayAsync()) == approvedFacts
            && ReviewRules.Serialize(await reviews.HistoryAsync(game.GameId, default)) == approvalHistory,
            "Reset of reopened draft hid approved facts or changed approval history.");
        Check(!await db.PlayerBoxScoreAdvanced.AnyAsync(x => x.GameId == game.GameId)
            && (await db.PlayerGameBoxscore.Where(x => x.GameId == game.GameId).ToArrayAsync()).All(x => x.SourceBpm is null),
            "Reset revealed old advanced statistics for previously corrected facts.");
        using (var reapproved = await client.PostAsJsonAsync($"/api/data-reviews/{detail.Summary.ReviewId}/approve", request with { Version = detail.Summary.Version })) Check(reapproved.IsSuccessStatusCode, "New revision approval failed.");
        Check(ReviewRules.Read<ReviewCheck[]>((await reviews.HistoryAsync(game.GameId, default)).First().ConfirmedChecksJson).Length == allChecks.Length, "Checklist signoff was missing from audit history.");
        var changed = ReviewRules.Clone(valid); changed.PlayerBoxScores.Single(x => x.PlayerId == playerIds[0] && x.ScopeNo == 1).Ast = 2;
        await importer.ImportAsync(context, changed);
        var changedReview = (await reviews.GetCurrentAsync(game.GameId, default))!;
        Check(ReviewRules.Read<ReviewIssue[]>(changedReview.IssuesJson).Any(x => x.Code == "source_changed") && !await db.TeamBoxScores.AnyAsync(x => x.GameId == game.GameId), "Changed source did not open a new review.");
        Check((await reviews.HistoryAsync(game.GameId, default)).Count == 2, "Earlier approvals were lost.");
        await services.GetRequiredService<IScrapeRunService>().CompleteAsync(context, new(1, 0, 0));
        await app.StopAsync();
        Console.WriteLine("Data review verification passed: real HTTP filters/drafts/validation/409, non-destructive quarantine, analytical isolation, atomic approval rollback, immutable source/audit, protected corrections and changed-source revisions, persistent issue checks, stale-value invalidation and mandatory complete signoff, propagated totals stored once with unattributed turnovers preserved, persistent draft reset/rollback/409 and approved-data protection.");
    }
    private static async Task Sql(string connectionString, string sql) { await using var c = new NpgsqlConnection(connectionString); await c.OpenAsync(); await using var cmd = new NpgsqlCommand(sql, c); await cmd.ExecuteNonQueryAsync(); }
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
}

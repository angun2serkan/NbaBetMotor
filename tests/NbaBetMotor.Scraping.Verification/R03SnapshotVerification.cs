using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.H2MinutesSnapshots;
using Npgsql;

internal static partial class H2MinutesStudiesVerification
{
    private const string Snapshots = "/api/models/h2-minutes/snapshots";

    private static async Task VerifySnapshotHttp(HttpClient client, IServiceProvider services, string connection)
    {
        await using var db = Context(connection);
        var main = await db.Games.SingleAsync(g => g.GameDate == new DateOnly(2023, 1, 1));
        var gameId = main.GameId;
        var team = await db.GameTeams.SingleAsync(t => t.GameId == gameId && t.Side == "home");
        var rankedPlayers = await (from p in db.Players join r in db.GamePlayers on p.PlayerId equals r.PlayerId
            where r.GameId == gameId orderby p.PlayerId select p).Take(2).ToArrayAsync();
        var sourceId = await db.SourceSnapshots.OrderBy(s => s.SnapshotId).Select(s => s.SnapshotId).FirstAsync();
        var version = new TeamDepthChartVersion { SourceSnapshotId = sourceId, TeamSeasonId = team.TeamSeasonId,
            ParserVersion = "r03-fixture", ContentSha256 = new string('3', 64) };
        db.Add(version);
        await db.SaveChangesAsync();
        for (var i = 0; i < rankedPlayers.Length; i++) db.Add(new TeamDepthChartEntry
        {
            VersionId = version.VersionId, PlayerId = rankedPlayers[i].PlayerId, PositionCode = "PG",
            SourceOrder = (short)(i + 1), PositionRaw = "Point Guard", SourcePlayerName = rankedPlayers[i].FullName
        });
        db.Add(new TeamDepthChart { TeamSeasonId = team.TeamSeasonId, CurrentVersionId = version.VersionId, LastSuccessfulSnapshotId = sourceId });
        await db.SaveChangesAsync();
        await using var management = services.CreateAsyncScope();
        var charts = management.ServiceProvider.GetRequiredService<IDepthChartLayoutService>();
        var initial = await charts.GetAsync(team.TeamSeasonId);
        var revision = await SaveLayout(initial, reverse: false);
        var playerId = rankedPlayers[0].PlayerId;
        var reportCount = (await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports")).Total;
        await Error(client, HttpMethod.Post, Snapshots, HttpStatusCode.BadRequest, new H2SnapshotRequest("single_game", null, "bad"));
        await Error(client, HttpMethod.Post, Snapshots, HttpStatusCode.BadRequest, new H2SnapshotRequest("four_seasons", gameId, "bad"));
        await Error(client, HttpMethod.Post, Snapshots, HttpStatusCode.BadRequest, new H2SnapshotRequest("single_game", long.MaxValue, "bad"));
        var cancelled = await Start("cancelled", "four_seasons");
        await Error(client, HttpMethod.Post, Snapshots, HttpStatusCode.Conflict, new H2SnapshotRequest("single_game", gameId, "cancelled"));
        using (var response = await client.PostAsync($"{Snapshots}/{cancelled.Id}/cancel", null))
            Check((await response.Content.ReadFromJsonAsync<H2SnapshotJob>(Json))?.Status == "cancelled", "Snapshot cancellation was not durable.");

        // Reject the first label write in this disposable database. After the target transaction
        // rolls back, the persisted input must be complete and its unscored rows invisible via HTTP.
        var interrupted = await Start("fault_at_labels");
        await db.Database.ExecuteSqlRawAsync("""
            CREATE FUNCTION ml.fail_test_label() RETURNS trigger LANGUAGE plpgsql AS $$
              BEGIN RAISE EXCEPTION 'isolated R03 target fault'; END $$;
            CREATE TRIGGER r03_test_fault BEFORE INSERT ON ml.h2_snapshot_targets
            FOR EACH ROW EXECUTE FUNCTION ml.fail_test_label();
            """);
        try
        {
            try { await Process(); throw new InvalidOperationException("Expected target fixture error."); }
            catch (PostgresException e) when (e.SqlState == "P0001" && e.MessageText == "isolated R03 target fault") { }
            var frozen = await db.H2SnapshotGames.AsNoTracking().SingleAsync(g => g.RunId == interrupted.Id);
            Check(frozen.InputHash != null && frozen.TargetHash == null && frozen.PlayerCount == 5
                && await db.H2SnapshotInputs.AnyAsync(i => i.Hash == frozen.InputHash) && !await db.H2SnapshotTargets.AnyAsync(),
                "Failed target phase discarded inputs or exposed a partial target.");
            Check((await Get<H2SnapshotJob>(client, Snapshots + "/" + interrupted.Id)).Status == "failed", "Target failure not recorded.");
            await Error(client, HttpMethod.Get, $"{Snapshots}/{interrupted.Id}/games", HttpStatusCode.Conflict);
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER r03_test_fault ON ml.h2_snapshot_targets; DROP FUNCTION ml.fail_test_label()");
        }

        var first = await Start("single_first");
        var retry = await Start("single_first");
        Check(first.Id == retry.Id, "Repeated request key created a second job.");
        await Process();
        var job = await Get<H2SnapshotJob>(client, $"{Snapshots}/{first.Id}");
        var baseline = await Get<H2SnapshotReport>(client, $"/api/reports/{first.Id}");
        var metrics = baseline.Seasons.Single();
        Check(job.Status == "completed" && job.ReportId == first.Id && baseline.ReportType == "halftime_snapshot"
            && metrics.Games == 1 && metrics.PlayerGames == 5 && metrics.ZeroH1 == 1 && metrics.ValidTargets == 2 && metrics.MissingTargets == 3,
            "Snapshot report miscounted candidates, zero minutes or missing labels.");
        await Error(client, HttpMethod.Get, $"{Snapshots}/{job.Id}/games?page=0", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, $"{Snapshots}/{job.Id}/games?seasonEndYear=2027", HttpStatusCode.BadRequest);
        var page = await Get<H2MinutesPage<H2SnapshotMatch>>(client, $"{Snapshots}/{first.Id}/games?seasonEndYear=2023&pageSize=1");
        Check(page.Total == 1 && page.Items.Single().InputHash != null && page.Items.Single().Status == "included",
            "Published game was missing from paginated season coverage.");
        Check((await Get<H2MinutesPage<H2SnapshotMatch>>(client, $"{Snapshots}/{first.Id}/games?page=2&pageSize=1")).Items.Count == 0,
            "Pagination repeated the selected game.");
        var archive = await Get<JsonElement>(client, $"{Snapshots}/{first.Id}/games/{gameId}");
        Check(archive.GetProperty("unlistedRoster").GetArrayLength() == 1 && archive.GetProperty("players").GetArrayLength() == 5,
            "Game archive mixed broad roster with halftime candidates.");
        var firstPlayer = await Detail(first.Id);
        var frozenInput = firstPlayer.GetProperty("input");
        Check(frozenInput.GetProperty("depthRevisionId").GetInt64() == revision.LayoutRevisionId && Rank(firstPlayer) == 1
            && firstPlayer.GetProperty("target").GetProperty("h2Seconds").GetInt32() == 600,
            "Player details lost the frozen hierarchy or second-half label.");
        Check(!frozenInput.TryGetProperty("target", out _) && !frozenInput.GetProperty("halftime").TryGetProperty("q3", out _),
            "Stored H1 payload contains a target.");
        var unchanged = await Start("same_sources_new_request");
        await Process();
        var unchangedReport = await Get<H2SnapshotReport>(client, $"/api/reports/{unchanged.Id}");
        Check(unchangedReport.InputHash == baseline.InputHash && unchangedReport.TargetHash == baseline.TargetHash
            && await db.H2SnapshotInputs.CountAsync() == 1 && await db.H2SnapshotTargets.CountAsync() == 1,
            "Deterministic replay failed to reuse the identical content-addressed input and target.");

        var q3 = await db.PlayerBoxScores.SingleAsync(p => p.GameId == gameId && p.PlayerId == playerId && p.ScopeNo == 3);
        q3.SecondsPlayed = 101;
        await db.SaveChangesAsync();
        var outcomeOnly = await Start("changed_label");
        await Process();
        var labelReport = await Get<H2SnapshotReport>(client, $"/api/reports/{outcomeOnly.Id}");
        Check(labelReport.InputHash == baseline.InputHash && labelReport.TargetHash != baseline.TargetHash
            && (await Detail(outcomeOnly.Id)).GetProperty("target").GetProperty("h2Seconds").GetInt32() == 401,
            "Changed Q3 mutated the frozen input hash or failed to generate a new target.");
        var nextRevision = await SaveLayout(revision, reverse: true);
        var chartOnly = await Start("changed_chart");
        await Process();
        var chartReport = await Get<H2SnapshotReport>(client, $"/api/reports/{chartOnly.Id}");
        var later = await Detail(chartOnly.Id);
        Check(chartReport.InputHash != labelReport.InputHash && chartReport.TargetHash == labelReport.TargetHash && Rank(later) == 2
            && later.GetProperty("input").GetProperty("depthRevisionId").GetInt64() == nextRevision.LayoutRevisionId,
            "Chart revision failed to update the new input independently of the target.");
        Check((await Detail(first.Id)).GetRawText() == firstPlayer.GetRawText(), "Older snapshot changed after a source correction or layout edit.");
        var reports = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports?page=1&pageSize=1");
        var nextPage = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports?page=2&pageSize=1");
        Check(reports.Total == reportCount + 4 && reports.Items.Single().Id == chartOnly.Id && nextPage.Items.Single().Id == outcomeOnly.Id,
            "Reports counted failed/cancelled jobs or lost page ordering.");

        Task<DepthChartLayoutResponse> SaveLayout(DepthChartLayoutResponse layout, bool reverse) =>
            charts.SaveAsync(team.TeamSeasonId, new(layout.LayoutRevisionId, version.VersionId, version.VersionId,
                layout.Cards.Select(c => new DepthChartLayoutPlacement(c.CardId, c.PlayerId, c.PositionCode, reverse ? 3 - c.Order : c.Order)).ToArray()));
        async Task<H2SnapshotJob> Start(string key, string scope = "single_game")
        {
            using var response = await client.PostAsJsonAsync(Snapshots, new H2SnapshotRequest(scope, scope == "single_game" ? gameId : null, key));
            Check(response.StatusCode == HttpStatusCode.Accepted && response.Headers.Location != null, "Failed to create snapshot job: " + await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<H2SnapshotJob>(Json))!;
        }
        async Task Process()
        {
            await using var worker = services.CreateAsyncScope();
            Check(await worker.ServiceProvider.GetRequiredService<R03SnapshotBuilder>().ProcessNextAsync(default), "Claim failed for a queued snapshot.");
        }
        Task<JsonElement> Detail(Guid id) => Get<JsonElement>(client, $"{Snapshots}/{id}/games/{gameId}/players/{playerId}");
        static int Rank(JsonElement player) => player.GetProperty("input").GetProperty("depthPositions").EnumerateArray().Single().GetProperty("rank").GetInt32();
    }
}

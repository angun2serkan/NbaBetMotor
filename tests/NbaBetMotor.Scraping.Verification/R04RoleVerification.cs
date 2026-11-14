using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.H2MinutesSnapshots;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;

internal static partial class H2MinutesStudiesVerification
{
    private const string Analyses = "/api/models/h2-minutes/role-analyses";

    private static async Task VerifyR04Http(HttpClient client, IServiceProvider services, string connection)
    {
        var before = _checks;
        await Error(client, HttpMethod.Get, Analyses + "/latest", HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Post, Analyses, HttpStatusCode.Conflict, new H2RoleRequest("no-four-season-publication"));
        await Error(client, HttpMethod.Post, Analyses, HttpStatusCode.BadRequest, new H2RoleRequest("invalid", -1, 5));
        await Error(client, HttpMethod.Post, Analyses, HttpStatusCode.BadRequest, new H2RoleRequest("invalid", 60, 0));
        var (games, player, team, excluded) = await SeedRoleGames(connection);
        var source = await PublishSource("four-season-role-source");
        await VerifyRoleSourceIntegrity(connection, source.Id, games[0]);
        var count = (await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports")).Total;

        var cancelled = await Start(new("cancel-role"));
        using (var response = await client.PostAsync($"{Analyses}/{cancelled.Id}/cancel", null))
            Check(response.IsSuccessStatusCode && (await response.Content.ReadFromJsonAsync<H2RoleJob>(Json))?.Status == "cancelled", "R04 cancellation was not durable.");
        await Error(client, HttpMethod.Get, $"{Analyses}/{cancelled.Id}/teams?seasonEndYear=2025", HttpStatusCode.Conflict);
        await Error(client, HttpMethod.Get, $"/api/reports/{cancelled.Id}", HttpStatusCode.NotFound);
        var request = new H2RoleRequest("role-same-request", 60, 5);
        var races = await Task.WhenAll(Start(request), Start(request));
        var first = races[0];
        Check(first.Id == races[1].Id && first.SourceRunId == source.Id && first.Status == "queued", "Concurrent R04 requests created duplicate jobs or lost the pinned source.");
        await Error(client, HttpMethod.Post, Analyses, HttpStatusCode.Conflict, request with { MinGames = 2 });
        await Error(client, HttpMethod.Get, $"/api/reports/{first.Id}", HttpStatusCode.NotFound);
        await Process();
        var completed = await Get<H2RoleJob>(client, Analyses + "/latest");
        var report = await Get<H2RoleReport>(client, $"/api/reports/{first.Id}");
        Check(report.EligibleRosterVersion == H2SnapshotReport.CurrentRoster && source.EligibleRosterVersion == H2SnapshotReport.CurrentRoster,
            "Published source and analysis omitted the verified quarter-roster version.");
        var legacySource = JsonSerializer.SerializeToNode(source, Json)!.AsObject();
        var legacyReport = JsonSerializer.SerializeToNode(report, Json)!.AsObject();
        legacySource.Remove("eligibleRosterVersion");
        legacyReport.Remove("eligibleRosterVersion");
        Check(legacySource.Deserialize<H2SnapshotReport>(Json)!.EligibleRosterVersion == H2SnapshotReport.LegacyRoster
            && legacyReport.Deserialize<H2RoleReport>(Json)!.EligibleRosterVersion == H2SnapshotReport.LegacyRoster,
            "Old publications lost their historical roster definition.");
        Check(completed.Id == first.Id && completed.ReportId == first.Id && completed.ProcessedSeasons == 4
            && completed.Status == "completed" && report.SourceInputHash == source.InputHash && report.SourceTargetHash == source.TargetHash
            && report.ReportType == "role_analysis" && report.ToleranceSeconds == 60 && report.MinGames == 5,
            "R04 did not publish its immutable settings, four season checkpoints and both R03 manifest hashes.");
        var seasons = report.Seasons.Select(s => s.Deserialize<R04SeasonSummary>(Json)!).ToArray();
        Check(seasons.Select(s => s.SeasonEndYear).SequenceEqual(new[] { 2023, 2024, 2025, 2026 }) && seasons[0].HistoryOnlyGames == 1
            && seasons[2].Games == 7 && seasons[2].Covered == 2 && seasons[3].Games == 0 && seasons[3].PlayerGames == 0,
            "R04 lost warmup, five-game support or all-excluded season coverage.");
        var path = $"{Analyses}/{first.Id}";
        var teams = await Get<H2RoleTeam[]>(client, path + "/teams?seasonEndYear=2025");
        var page = await Get<H2MinutesPage<H2RoleMatch>>(client, path + $"/games?teamSeasonId={team}&seasonEndYear=2025&page=2&pageSize=2");
        Check(teams.Length == 2 && teams.Any(t => t.TeamSeasonId == team) && page.Total == 7
            && page.Items.Select(x => x.GameId).SequenceEqual(new[] { games[4], games[3] }), "R04 team/date filters and pagination returned incorrect games.");
        Check((await Get<H2MinutesPage<H2RoleMatch>>(client, path + "/games?seasonEndYear=2025&teamSeasonId=999999")).Total == 0
            && (await Get<H2RoleTeam[]>(client, path + "/teams?seasonEndYear=2026")).Length == 0, "R04 returned games or teams outside the filter.");
        await Error(client, HttpMethod.Get, path + "/games?seasonEndYear=2027", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/games?seasonEndYear=2025&page=0", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + $"/games/{excluded}", HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Get, path + $"/games/{games[^1]}/players/999999", HttpStatusCode.NotFound);
        await using var db = Context(connection);
        var warmup = await db.Games.SingleAsync(g => g.GameDate == new DateOnly(2022, 12, 31));
        await Error(client, HttpMethod.Get, path + $"/games/{warmup.GameId}", HttpStatusCode.NotFound);
        var game = await Get<R04GameAnalysis>(client, path + $"/games/{games[^1]}");
        var detail = await Player(first.Id, games[^1]);
        Check(game.Players.Single().H2Seconds == 720 && detail.Player.ExpectedH2Seconds == 600 && detail.Similar.Valid == 6
            && detail.Points.All(p => p.GameDate < detail.GameDate) && detail.Card.AsOfDateExclusive == detail.GameDate,
            "Selected-game H2 leaked into the expectation or card/point cutoff changed.");
        var earlier = await Player(first.Id, games[4]);
        Check(earlier.Player.Status == "low_support" && earlier.Similar.Valid == 4 && earlier.Player.ExpectedH2Seconds is null,
            "R04 displayed a point estimate below the chosen support threshold.");

        var variant = await Start(new("second-role-setting", 0, 4));
        await Process();
        var changed = await Player(variant.Id, games[4]);
        Check(changed.Player.ExpectedH2Seconds == 600 && changed.MinGames == 4 && changed.ToleranceSeconds == 0
            && JsonSerializer.Serialize(await Player(first.Id, games[4]), Json) == JsonSerializer.Serialize(earlier, Json)
            && await db.H2RoleSeasonData.CountAsync() == 4, "An alternative setting rewrote an older detail or duplicated frozen season data.");
        var merged = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports?pageSize=100");
        Check(merged.Total == count + 2 && merged.Items.Any(r => r.Id == first.Id && r.Title == report.Title)
            && merged.Items.All(r => r.Id != cancelled.Id), "Reports pagination omitted R04 or included an unpublished job.");

        // The reports must also keep the pinned R03 publication after the live box score is corrected.
        var quarter = await db.PlayerBoxScores.SingleAsync(p => p.GameId == games[0] && p.PlayerId == player && p.ScopeNo == 3);
        quarter.SecondsPlayed = 180;
        await db.SaveChangesAsync();
        var revised = await PublishSource("corrected-role-source");
        var newJob = await Start(new("role-corrected-source"));
        Check(newJob.SourceRunId == revised.Id && revised.TargetHash != source.TargetHash
            && (await Start(request)).SourceRunId == source.Id, "A retry silently selected a newer R03 publication.");
        await Process();
        Check((await Player(newJob.Id, games[^1])).Player.ExpectedH2Seconds == 580
            && (await Player(first.Id, games[^1])).Player.ExpectedH2Seconds == 600,
            "Correcting raw data changed archived R04 results or failed to update a new analysis.");
        Console.WriteLine($"R04 publication verification passed: {_checks - before} isolated HTTP, archive, pinning, cancellation and settings checks.");

        Task<R04PlayerAnalysis> Player(Guid id, long gameId) => Get<R04PlayerAnalysis>(client, $"{Analyses}/{id}/games/{gameId}/players/{player}");
        async Task<H2SnapshotReport> PublishSource(string key)
        {
            using var response = await client.PostAsJsonAsync(Snapshots, new H2SnapshotRequest("four_seasons", null, key));
            Check(response.StatusCode == HttpStatusCode.Accepted, "Four-season R03 fixture was not accepted.");
            var job = (await response.Content.ReadFromJsonAsync<H2SnapshotJob>(Json))!;
            await using var scope = services.CreateAsyncScope();
            Check(await scope.ServiceProvider.GetRequiredService<R03SnapshotBuilder>().ProcessNextAsync(default), "Could not publish four-season R03 fixture.");
            return await Get<H2SnapshotReport>(client, $"/api/reports/{job.Id}");
        }
        async Task<H2RoleJob> Start(H2RoleRequest settings)
        {
            using var response = await client.PostAsJsonAsync(Analyses, settings);
            Check(response.StatusCode == HttpStatusCode.Accepted && response.Headers.Location != null, "R04 POST failed: " + await response.Content.ReadAsStringAsync());
            return (await response.Content.ReadFromJsonAsync<H2RoleJob>(Json))!;
        }
        async Task Process()
        {
            await using var scope = services.CreateAsyncScope();
            Check(await scope.ServiceProvider.GetRequiredService<H2RoleAnalysisBuilder>().ProcessNextAsync(default), "R04 worker did not claim queued job.");
        }
    }

    private static async Task VerifyRoleSourceIntegrity(string connection, Guid sourceId, long gameId)
    {
        await using var db = Context(connection);
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await db.H2SnapshotGames.Where(g => g.RunId == sourceId && g.GameId == gameId)
                .ExecuteUpdateAsync(s => s.SetProperty(g => g.ExclusionReason, "unexpected exclusion"));
            await Reject(() => R04Source.OpenAsync(db, sourceId, default), "R04 accepted a modified R03 catalogue.");
            await transaction.RollbackAsync();
        }
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            var hash = await db.H2SnapshotGames.Where(g => g.RunId == sourceId && g.GameId == gameId).Select(g => g.TargetHash).SingleAsync();
            await db.H2SnapshotTargets.Where(t => t.Hash == hash).ExecuteUpdateAsync(s => s.SetProperty(t => t.Payload, t => t.Payload + " "));
            var source = await R04Source.OpenAsync(db, sourceId, default);
            await Reject(async () =>
            {
                await foreach (var _ in source.ReadSeasonAsync(2025)) { }
            }, "R04 accepted a modified target payload.");
            await transaction.RollbackAsync();
        }

        static async Task Reject(Func<Task> read, string message)
        {
            var rejected = false;
            try { await read(); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, message);
        }
    }

    private static async Task<(long[] Games, long Player, long Team, long Excluded)> SeedRoleGames(string connection)
    {
        await using var db = Context(connection);
        var third = new Season { StartYear = 2024, EndYear = 2025, Label = "R04 fixture 2024-25" };
        var fourth = new Season { StartYear = 2025, EndYear = 2026, Label = "R04 fixture 2025-26" };
        var player = new Player { FullName = "Role fixture player" };
        db.AddRange(third, fourth, player);
        await db.SaveChangesAsync();
        var franchises = await db.Franchises.OrderBy(t => t.FranchiseId).Take(2).ToArrayAsync();
        var teams = franchises.Select(f => new TeamSeason { SeasonId = third.SeasonId, FranchiseId = f.FranchiseId, Name = f.Name }).ToArray();
        var games = Enumerable.Range(1, 7).Select(day => new Game { SeasonId = third.SeasonId, GameDate = new(2025, 1, day),
            Status = "final", GameType = "regular_season", CountsTowardRegularSeason = true }).ToArray();
        var excluded = new Game { SeasonId = fourth.SeasonId, GameDate = new(2026, 1, 10), Status = "postponed", GameType = "regular_season", CountsTowardRegularSeason = true };
        db.AddRange(teams); db.AddRange(games); db.Add(excluded);
        await db.SaveChangesAsync();
        var snapshot = await db.SourceSnapshots.Select(s => s.SnapshotId).FirstAsync();
        foreach (var game in games)
        {
            db.Add(new GameTeam { GameId = game.GameId, SeasonId = third.SeasonId, TeamSeasonId = teams[0].TeamSeasonId, Side = "home" });
            db.Add(new GameTeam { GameId = game.GameId, SeasonId = third.SeasonId, TeamSeasonId = teams[1].TeamSeasonId, Side = "away" });
            for (short scope = 0; scope <= 4; scope++) db.Add(new GameScope { GameId = game.GameId, ScopeNo = scope, DurationSeconds = scope == 0 ? 2880 : 720 });
        }
        await db.SaveChangesAsync();
        foreach (var game in games)
        {
            db.Add(new GamePlayer { GameId = game.GameId, TeamSeasonId = teams[0].TeamSeasonId, PlayerId = player.PlayerId, ParticipationStatus = "played" });
            for (short scope = 1; scope <= 4; scope++)
                db.Add(new PlayerBoxScore { GameId = game.GameId, ScopeNo = scope, PlayerId = player.PlayerId, TeamSeasonId = teams[0].TeamSeasonId,
                    SourceSnapshotId = snapshot, ParticipatedInScope = true, SecondsPlayed = game == games[^1] && scope >= 3 ? 360 : 300 });
        }
        await db.SaveChangesAsync();
        return (games.Select(g => g.GameId).ToArray(), player.PlayerId, teams[0].TeamSeasonId, excluded.GameId);
    }
}

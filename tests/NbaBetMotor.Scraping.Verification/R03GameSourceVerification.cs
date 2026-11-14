using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.H2MinutesSnapshots;

internal static partial class H2MinutesStudiesVerification
{
    // Runs against the six-player inventory fixture inside the dedicated disposable H2 database.
    private static async Task VerifyR03GameSource(string connection)
    {
        await VerifyR03QuarterRoster(connection);
        await using var db = Context(connection);
        await using var tx = await db.Database.BeginTransactionAsync();
        var catalogue = await R03GameSource.ReadCatalogueAsync(db, 2023, default);
        var main = catalogue.Single(g => g.IsScored);
        var warmup = catalogue.Single(g => g.GameDate.Year == 2022);
        var future = catalogue.Single(g => g.GameDate > main.GameDate);
        Check(main.GameDate == new DateOnly(2023, 1, 1) && warmup.ExclusionReason == null && !warmup.IsScored,
            "R03 applied scoring cutoff to history or selected wrong scored day.");
        Check(future.ExclusionReason == "review_required" && !future.IsScored && future.ReviewVersion == 1,
            "R03 included a reviewed game or lost its review version.");
        Check(main.HomeTeam == "Inventory home" && main.AwayTeam == "Inventory away", "R03 lost home/away identity.");
        var inputs = await R03GameSource.ReadInputsAsync(db, [main.GameId], default);
        var h1 = inputs[main.GameId];
        var players = h1.Players.OrderBy(x => x.PlayerId).ToArray();
        Check(players.Length == 5 && h1.UnlistedRoster.Single().Reason == "not_listed_in_h1", "Candidate roster used final-game participation.");
        Check(players[0].H1.SecondsPlayed == 0 && players[0].Q1?.Participated == false && players[0].H1.Pf == 0,
            "Known zero H1 was excluded or encoded as missing.");
        Check(players[1].H1.SecondsPlayed == null && players[1].H1.Pf == null && players[1].Quality.Contains("unknown_h1_participation"),
            "Missing/unknown H1 became zero.");
        Check(players[2].H1.SecondsPlayed == null && players[2].Quality.Contains("q1_nonappearance_conflict"),
            "Nonappearance with positive seconds became valid zero.");
        Check(players[3].H1.SecondsPlayed == 600 && players[3].H1.Pf == 0 && players[3].H1.Fg2m == 0,
            "Known positive H1 minutes or canonical stats changed.");
        Check(players[4].Q1?.Stats.SecondsPlayed == null && players[4].Q2 == null && players[4].H1.SecondsPlayed == null,
            "Invalid 721-second quarter or missing other quarter became a valid half.");
        Check(h1.TeamScores.Count == 2 && h1.TeamScores.All(x => x.H1Points == 40 && x.ScoreDifference == 0),
            "Halftime score was read from the final score or included another quarter.");
        var baseline = Digest(h1);
        var actuals = await R03GameSource.ReadTargetsAsync(db, [main.GameId], default);
        var zeroH1Key = (main.GameId, players[0].PlayerId);
        Check(actuals[zeroH1Key].H2Seconds == 600 && !actuals.ContainsKey((main.GameId, players[1].PlayerId)),
            "H1=0 candidate's positive H2 or missing target was overwritten.");

        // Modify only information unavailable at halftime; both the frozen values and the complete
        // identity/coverage manifest must serialize identically. Label changes are checked independently.
        var source = await db.PlayerBoxScores.SingleAsync(x => x.GameId == main.GameId && x.PlayerId == players[0].PlayerId && x.ScopeNo == 3);
        source.SecondsPlayed = 42;
        var roster = await db.GamePlayers.SingleAsync(x => x.GameId == main.GameId && x.PlayerId == players[0].PlayerId);
        roster.ParticipationStatus = "inactive";
        var home = await db.GameTeams.SingleAsync(x => x.GameId == main.GameId && x.Side == "home");
        home.ReportedScore = 120;
        var secondHalfOnly = h1.UnlistedRoster.Single();
        db.Add(new PlayerBoxScore { GameId = main.GameId, PlayerId = secondHalfOnly.PlayerId,
            TeamSeasonId = secondHalfOnly.TeamSeasonId, ScopeNo = 3, SourceSnapshotId = source.SourceSnapshotId,
            ParticipatedInScope = true, SecondsPlayed = 300 });
        db.Add(new GamePlayer { GameId = future.GameId, PlayerId = players[0].PlayerId,
            TeamSeasonId = players[0].TeamSeasonId, ParticipationStatus = "played" });
        await db.SaveChangesAsync();
        db.Add(new PlayerBoxScore { GameId = future.GameId, PlayerId = players[0].PlayerId,
            TeamSeasonId = players[0].TeamSeasonId, ScopeNo = 1, SourceSnapshotId = source.SourceSnapshotId,
            ParticipatedInScope = true, SecondsPlayed = 700 });
        await db.SaveChangesAsync();
        var replay = (await R03GameSource.ReadInputsAsync(db, [main.GameId], default))[main.GameId];
        Check(Digest(replay) == baseline, "Q3/final/future data changed R03 halftime input.");
        var changedTargets = await R03GameSource.ReadTargetsAsync(db, [main.GameId], default);
        Check(changedTargets[zeroH1Key].H2Seconds == 342 && changedTargets[(main.GameId, secondHalfOnly.PlayerId)].H2Seconds == null,
            "Independent label read failed to distinguish changed H2 and missing Q4.");

        var q2 = await db.TeamBoxScores.SingleAsync(x => x.GameId == main.GameId && x.TeamSeasonId == main.HomeTeamSeasonId && x.ScopeNo == 2);
        q2.Pts = 26;
        await db.SaveChangesAsync();
        var changedInputs = (await R03GameSource.ReadInputsAsync(db, [main.GameId], default))[main.GameId];
        Check(Digest(changedInputs) != baseline && changedInputs.TeamScores.Single(x => x.Side == "away").ScoreDifference == -6
            && changedInputs.TeamScores.Single(x => x.Side == "home").ScoreDifference == 6,
            "H1 positive control did not change the hash and signed score margin.");
        var seasonId = (await db.Seasons.SingleAsync(s => s.EndYear == 2023)).SeasonId;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO nba.games (game_id, season_id, game_date, counts_toward_regular_season, game_type, status)
            OVERRIDING SYSTEM VALUE VALUES (4073, {seasonId}, DATE '2023-01-03', true, 'regular_season', 'final'),
                (4300, {seasonId}, DATE '2023-01-03', true, 'regular_season', 'final')
            """);
        var updated = await R03GameSource.ReadCatalogueAsync(db, 2023, default);
        Check(updated.Count(x => x.ExclusionReason == "user_excluded_invalid_quarter_seconds" && !x.IsScored) == 2,
            "Manually excluded quarter-error games remained eligible for scoring/history.");
        await tx.RollbackAsync();

        static string Digest(R03HalftimeGame value) =>
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
    }
}

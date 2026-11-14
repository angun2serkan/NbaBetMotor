using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.H2MinutesSnapshots;

internal static partial class H2MinutesStudiesVerification
{
    // The source fixture deliberately swaps the full-game outcome and quarter-only representation
    // of the same bench player. Only the period tables are evidence of H1 eligibility.
    private static async Task VerifyR03QuarterRoster(string connection)
    {
        await using var db = Context(connection);
        await using var tx = await db.Database.BeginTransactionAsync();
        var raw = Path.Combine(Path.GetTempPath(), "r03-quarter-fixture-" + Guid.NewGuid().ToString("N") + ".html");
        try
        {
            var game = await db.Games.SingleAsync(g => g.GameDate == new DateOnly(2022,12,31));
            var team = await (from t in db.TeamSeasons join s in db.GameTeams on t.TeamSeasonId equals s.TeamSeasonId
                where s.GameId == game.GameId && s.Side == "home" select t).SingleAsync();
            team.BrefCode = "FIX";
            var player = new Player { BrefPlayerId = "benchaa01", FullName = "Active bench fixture" };
            var unavailable = new Player { BrefPlayerId = "absentx01", FullName = "Inactive fixture" };
            db.AddRange(player, unavailable);
            var source = new SourceSnapshot { RunId = await db.ScrapeRuns.Select(x => x.RunId).FirstAsync(), Url = "https://example.test/quarter-roster",
                HttpStatus = 200, ParserVersion = "fixture", RawHtmlPath = raw };
            db.Add(source);
            await db.SaveChangesAsync();
            var active = new GamePlayer { GameId = game.GameId, PlayerId = player.PlayerId, TeamSeasonId = team.TeamSeasonId, ParticipationStatus = "dnp" };
            db.Add(active);
            db.Add(new GamePlayer { GameId = game.GameId, PlayerId = unavailable.PlayerId, TeamSeasonId = team.TeamSeasonId, ParticipationStatus = "dnd" });
            for (short q=1; q<=4; q++) db.Add(new BoxScoreCoverage { GameId = game.GameId, TeamSeasonId = team.TeamSeasonId, ScopeNo = q,
                Dataset = "player_basic", State = "available", SourceSnapshotId = source.SnapshotId });
            await ReplaceFile(playedInQ3:false);
            var h1 = (await R03GameSource.ReadInputsAsync(db,[game.GameId],default))[game.GameId];
            Check(h1.Players.Single().PlayerId == player.PlayerId && h1.Players.Single().H1.SecondsPlayed == 0
                && h1.UnlistedRoster.Single().PlayerId == unavailable.PlayerId && h1.QuarterSources.Count == 2,
                "Raw DNP was dropped, a did-not-dress player was included, or raw H1 proof was missing.");
            var labels = await R03GameSource.ReadTargetsAsync(db,[game.GameId],default);
            Check(labels[(game.GameId,player.PlayerId)].H2Seconds == 0 && !labels.ContainsKey((game.GameId,unavailable.PlayerId)),
                "Raw Q3/Q4 explicit DNP was not kept separate from absence or unknown.");
            active.ParticipationStatus = "played";
            db.Add(new PlayerBoxScore { GameId = game.GameId, PlayerId = player.PlayerId, TeamSeasonId = team.TeamSeasonId,
                ScopeNo = 3, SourceSnapshotId = source.SnapshotId, ParticipatedInScope = true, SecondsPlayed = 180 });
            await ReplaceFile(playedInQ3:true);
            var next = (await R03GameSource.ReadInputsAsync(db,[game.GameId],default))[game.GameId];
            var updated = await R03GameSource.ReadTargetsAsync(db,[game.GameId],default);
            Check(JsonSerializer.Serialize(next, Json) == JsonSerializer.Serialize(h1, Json) && updated[(game.GameId,player.PlayerId)].H2Seconds == 180,
                "The raw full-game DNP versus period-only no-appearance encoding leaked the future into the halftime input.");
            await File.AppendAllTextAsync(raw,"corrupted");
            bool rejected = false;
            try { await R03GameSource.ReadInputsAsync(db,[game.GameId],default); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "A referenced-but-corrupt raw quarter archive silently fell back to normalized rows.");

            async Task ReplaceFile(bool playedInQ3)
            {
                var html = new StringBuilder();
                for (short q=1; q<=4; q++)
                {
                    var activeCells = playedInQ3 && q == 3 ? "<td data-stat='mp'>3:00</td>"
                        : playedInQ3 ? "<td data-stat='reason'>&nbsp;</td>" : "<td data-stat='reason'>Did Not Play</td>";
                    html.Append($"<table id='box-FIX-q{q}-basic'><tbody><tr><th data-stat='player'><a href='/players/b/benchaa01.html'>Bench</a></th>{activeCells}</tr>" +
                        "<tr><th data-stat='player'><a href='/players/a/absentx01.html'>Absent</a></th><td data-stat='reason'>Did Not Dress</td></tr></tbody></table>");
                }
                var bytes = Encoding.UTF8.GetBytes(html.ToString());
                source.BodySha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
                await File.WriteAllBytesAsync(raw,bytes);
                await db.SaveChangesAsync();
            }
        }
        finally { File.Delete(raw); await tx.RollbackAsync(); }
    }
}

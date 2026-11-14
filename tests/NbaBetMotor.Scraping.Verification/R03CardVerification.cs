using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Infrastructure.H2MinutesSnapshots;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyR03Cards(string connection)
    {
        await using var db = Context(connection);
        var on = new DateOnly(2023, 1, 1);
        var gameId = await db.Games.Where(g => g.GameDate == on).Select(g => g.GameId).SingleAsync();
        var id = await db.GamePlayers.Where(p => p.GameId == gameId).OrderBy(p => p.PlayerId).Select(p => p.PlayerId).FirstAsync();
        var source = await R03CardSource.LoadAsync(db, 2023, []);
        var before = (await source.ReadDayAsync(on, [id]))[id];
        Check(before.Source == "no_prior_history" && before.Annual == null
            && before.Windows.All(w => w.H1.SecondsPerGame is null), "First appearance invented zero or an annual reference.");
        var after = (await source.ReadDayAsync(on.AddDays(2), [id]))[id];
        Check(after.Source == "derived_prior_games" && after.Windows.Select(w => w.Size).SequenceEqual([0, 5, 10, 20])
            && after.Windows.All(w => w.LatestObservedDate == on && w.GamesObserved == 1), "R03 lost canonical card history without an annual publication.");
        var backwards = (await source.ReadDayAsync(on, [id]))[id];
        Check(before.ResultHash == backwards.ResultHash && backwards.Windows.All(w => w.LatestObservedDate == null),
            "Reading an earlier date after advancing a card leaked later games.");
        var excluded = await R03CardSource.LoadAsync(db, 2023, [gameId]);
        var removed = (await excluded.ReadDayAsync(on.AddDays(2), [id]))[id];
        Check(removed.Source == "no_prior_history" && removed.Windows.All(w => w.GamesObserved == 0),
            "An excluded game contributed to a later card.");

        var prefix = new PlayerCardPrefix(id, 2023, null);
        var raw = Enumerable.Range(0, 25).Select(i => new CardGameInput(100+i, id, 2023, on.AddDays(i), 1, 1,
            i % 3 == 0 ? CardParticipation.DidNotPlay : CardParticipation.Played, i % 4 == 0,
            Enumerable.Range(1, 4).Select(q => new CardPeriodInput((short)q, true, i % 3 != 0,
                new CardStats { SecondsPlayed = i % 3 == 0 ? 0 : i * 10 + q, Pts = i % 3 == 0 ? 0 : q })).ToArray())).ToArray();
        prefix.Append(raw.Take(15));
        prefix.Append(raw.Skip(15));
        var cutoff = on.AddDays(raw.Length);
        var expected = new DailyStateCalculator().Calculate(id, 2023, cutoff, raw);
        var current = prefix.At(cutoff);
        foreach (var n in new[]{ 0, 5, 10, 20 })
        {
            var left = n == 0 ? current.SeasonToDate : current.Windows[n];
            var right = n == 0 ? expected.SeasonToDate : expected.Windows[n];
            Check(left.RosterGameIds.SequenceEqual(right.RosterGameIds) && left.PlayedGameIds.SequenceEqual(right.PlayedGameIds)
                && left.Halves[CardScope.H1].Metrics["secondsPlayed"] == right.Halves[CardScope.H1].Metrics["secondsPlayed"]
                && left.Halves[CardScope.H2].Metrics["secondsPlayed"] == right.Halves[CardScope.H2].Metrics["secondsPlayed"],
                $"R03 clean prefix diverged from the existing player card for window {n}.");
        }
        bool rejected = false;
        try { prefix.At(cutoff.AddDays(-1)); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "R03 allowed a game from the target day into its own card.");
    }
}

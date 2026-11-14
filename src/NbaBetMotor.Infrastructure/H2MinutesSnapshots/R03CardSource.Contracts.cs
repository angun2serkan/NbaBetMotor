using NbaBetMotor.Application.PlayerCards;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

public sealed record R03CardInput(string Source, DateOnly AsOfDateExclusive, string ProfileVersion,
    long? SourceSnapshotId, long? DatasetId, string? ManifestHash, long? PlayerDayId, string ResultHash,
    long? AnnualPublicationId, long? AnnualCardId, string? AnnualResultHash, R03CardWindow? Annual,
    IReadOnlyList<R03CardWindow> Windows, string Status);

public sealed record R03CardWindow(int Size, int GamesObserved, int GamesPlayed, DateOnly? LatestObservedDate,
    decimal? Participation, decimal? StarterFrequency, R03CardHalf H1, R03CardHalf H2);

public sealed record R03CardHalf(decimal? SecondsPerGame, int ValidGames, int MissingGames,
    decimal? WeightedSecondsPerGame, decimal? RosterMinutesPerGame, IReadOnlyDictionary<string, R03CardMetric> Stats);
public sealed record R03CardMetric(decimal? PerGame, int ValidGames, int MissingGames);

public sealed partial class R03CardSource
{
    private static readonly int[] Sizes = [0, 5, 10, 20];
    private static readonly string[] MetricKeys = ["fgm", "fga", "fg2m", "fg2a", "fg3m", "fg3a", "ftm", "fta",
        "orb", "drb", "trb", "ast", "stl", "blk", "tov", "pf", "pts"];

    private static R03CardWindow Window(CardWindowSummary value) =>
        new(value.WindowSize ?? 0, value.GamesObserved, value.GamesPlayed, value.LatestObservedDate,
            value.Participation.Value, value.StarterFrequency.Value, Half(value.Halves[CardScope.H1]), Half(value.Halves[CardScope.H2]));

    private static R03CardHalf Half(CardScopeSummary half)
    {
        var seconds = half.Metrics["secondsPlayed"];
        return new(seconds.PerGame, seconds.ValidGames, seconds.MissingGames, seconds.WeightedPerGame,
            half.Metrics["rosterMinutesPlayed"].PerGame, MetricKeys.ToDictionary(key => key, key =>
            {
                var metric = half.Metrics[key];
                return new R03CardMetric(metric.PerGame, metric.ValidGames, metric.MissingGames);
            }));
    }
}

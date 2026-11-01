using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.PlayerCards;

public sealed partial class HistoricalPlayerDatasetStore
{
    private sealed record PlayerProjection(HistoricalPlayerDayRecord Player,
        IReadOnlyList<HistoricalPlayerWindowRecord> Windows, IReadOnlyList<HistoricalPlayerWindowHalfRecord> Halves);

    private static readonly string[] MetricKeys = ["secondsPlayed", "minutesPlayed", "fgm", "fga", "fg2m", "fg2a", "fg3m", "fg3a",
        "ftm", "fta", "orb", "drb", "trb", "ast", "stl", "blk", "tov", "pf", "pts", "rosterMinutesPlayed"];
    private static readonly string[] RatioKeys = ["fg2AttemptShare", "fg3AttemptShare", "ftAttemptRatio", "efg", "astTov",
        "courtTimeShare", "teamFgaShare", "teamFtaShare", "teamFg3aShare"];

    private IReadOnlyList<PlayerProjection> ProjectDay(HistoricalPlayerDatasetRecord dataset, FrozenMetadata metadata,
        CardProfileRecord profile, HistoricalCalculatedDay day, int expectedCount)
    {
        if (day.SourceId != dataset.SourceId || day.SourceHash != metadata.Source.SourceHash
            || day.ReferencePublicationId != dataset.ReferencePublicationId
            || day.ReferenceManifestHash != metadata.Reference.ManifestHash)
            throw new ArgumentException("Calculated day does not use the dataset's pinned source and annual manifest.", nameof(day));
        var prefix = metadata.Games.Where(x => x.GameDate < day.AsOfDateExclusive).ToArray();
        var expected = metadata.Annual.Keys.Concat(prefix.SelectMany(x => x.RosterPlayerIds)).Distinct().Order().ToArray();
        if (day.Players is null || day.Players.Any(x => x is null)
            || day.Players.Count != expectedCount || day.Players.Count != expected.Length
            || !day.Players.Select(x => x.PlayerId).Order().SequenceEqual(expected))
            throw new ArgumentException("Calculated day must contain the exact frozen prefix player universe once.", nameof(day));
        var at = clock.GetUtcNow();
        var result = new List<PlayerProjection>(expected.Length);
        foreach (var calculated in day.Players.OrderBy(x => x.PlayerId))
        {
            var value = calculated.Value ?? throw new ArgumentException("Calculated player result is missing.", nameof(day));
            metadata.Annual.TryGetValue(calculated.PlayerId, out var annual);
            if (calculated.AnnualCardId != annual?.CardId || calculated.AnnualResultHash != annual?.ResultHash
                || value.PlayerId != calculated.PlayerId || value.TargetSeasonEndYear != dataset.SeasonEndYear
                || value.AsOfDateExclusive != day.AsOfDateExclusive || value.ProfileVersion != profile.Version
                || value.CalculatorVersion != profile.CalculatorVersion
                || value.ReferenceStatus != (annual is null ? "annual_reference_missing" : "available")
                || value.ReferenceSeasonEndYear != (annual is null ? (int?)null : dataset.SeasonEndYear - 1))
                throw new ArgumentException("Calculated player provenance or version does not match the pinned dataset.", nameof(day));
            var playerPrefix = prefix.Where(x => x.RosterPlayerIds.Contains(calculated.PlayerId)).ToArray();
            var included = playerPrefix.Where(x => !x.IsExcluded).OrderByDescending(x => x.GameDate).ThenBy(x => x.GameId).ToArray();
            var excluded = playerPrefix.Where(x => x.IsExcluded).ToArray();
            var coverage = value.Coverage;
            var coverageStatus = included.Length == 0 && excluded.Length > 0 ? "all_observed_games_excluded"
                : prefix.Any(x => x.IsExcluded) ? "review_games_excluded" : "complete";
            var reviewPolicy = metadata.Source.ExclusionPolicy == HistoricalExclusionPolicy.Full
                ? HistoricalExclusionPolicy.Full : "exclude_pending_reviews_v1";
            if (coverage is null || coverage.ReviewPolicy != reviewPolicy
                || coverage.SeasonGameCount != prefix.Length || coverage.IncludedSeasonGameCount != prefix.Count(x => !x.IsExcluded)
                || coverage.ExcludedSeasonGameCount != prefix.Count(x => x.IsExcluded)
                || coverage.IncludedPlayerGames != included.Length || coverage.ExcludedPlayerGames != excluded.Length
                || coverage.Status != coverageStatus
                || !coverage.ExcludedPlayerGameIds.Order().SequenceEqual(excluded.Select(x => x.GameId).Order()))
                throw new ArgumentException("Calculated player coverage does not match the frozen past prefix.", nameof(day));
            var expectedStatus = included.Length == 0 ? (excluded.Length > 0 ? "no_usable_history" : "empty_current_season")
                : value.SeasonToDate.GamesPlayed == 0 ? "no_played_games" : "ready";
            if (value.Status != expectedStatus || value.Windows.Count != 3
                || !value.Windows.Keys.Order().SequenceEqual(CardCalculationProfile.WindowLengths)
                || value.DaysSinceLastObservation != DaysSince(day.AsOfDateExclusive, value.SeasonToDate.LatestObservedDate)
                || value.DaysSinceLastParticipation != DaysSince(day.AsOfDateExclusive, value.SeasonToDate.LatestPlayedDate)
                || value.TeamStints.Any(x => x.FirstObservedDate < new DateOnly(dataset.SeasonEndYear - 1, 10, 1)
                    || x.LastObservedDate >= day.AsOfDateExclusive || x.FirstObservedDate > x.LastObservedDate))
                throw new ArgumentException("Calculated player state does not match its temporal scope.", nameof(day));
            var windows = new List<HistoricalPlayerWindowRecord>(4);
            var halves = new List<HistoricalPlayerWindowHalfRecord>(8);
            AddWindow(0, value.SeasonToDate);
            foreach (var size in CardCalculationProfile.WindowLengths) AddWindow(size, value.Windows[size]);
            var player = new HistoricalPlayerDayRecord
            {
                DatasetId = dataset.DatasetId, AsOfDateExclusive = day.AsOfDateExclusive, PlayerId = calculated.PlayerId,
                AnnualCardId = calculated.AnnualCardId, Status = value.Status, IncludedPlayerGames = included.Length,
                ExcludedPlayerGames = excluded.Length, CoverageStatus = coverageStatus,
                DaysSinceLastObservation = value.DaysSinceLastObservation, DaysSinceLastParticipation = value.DaysSinceLastParticipation,
                InputHash = PlayerInputHash(metadata, profile, day.AsOfDateExclusive, calculated.PlayerId,
                    calculated.AnnualCardId, calculated.AnnualResultHash),
                ResultHash = "", IssuesJson = CardStorageJson.Write(value.Issues),
                TeamStintsJson = CardStorageJson.Write(value.TeamStints), CalculatedAt = at
            };
            player.ResultHash = ResultHash(player, windows, halves);
            result.Add(new(player, windows.AsReadOnly(), halves.AsReadOnly()));

            void AddWindow(int size, CardWindowSummary window)
            {
                ValidateWindow(window, size, included, day.AsOfDateExclusive);
                windows.Add(new HistoricalPlayerWindowRecord
                {
                    WindowSize = checked((short)size), HalfLife = window.HalfLife.HasValue ? checked((short)window.HalfLife.Value) : null,
                    GamesObserved = window.GamesObserved, GamesPlayed = window.GamesPlayed,
                    GamesParticipationKnown = window.GamesParticipationKnown, FirstObservedDate = window.FirstObservedDate,
                    LatestObservedDate = window.LatestObservedDate, LatestPlayedDate = window.LatestPlayedDate,
                    // Season membership is reconstructed from the shared immutable source, never repeated per player/day.
                    PlayedGameIds = size == 0 ? null : window.PlayedGameIds.ToArray(),
                    RosterGameIds = size == 0 ? null : window.RosterGameIds.ToArray(),
                    Participation = Ratio(window.Participation), StarterFrequency = Ratio(window.StarterFrequency),
                    H2TimeShare = Ratio(window.H2TimeShare)
                });
                foreach (var scope in new[] { CardScope.H1, CardScope.H2 }) halves.Add(Half(size, window.Halves[scope]));
            }
        }
        return result.AsReadOnly();
    }

    private static int? DaysSince(DateOnly cutoff, DateOnly? observed) => observed.HasValue ? cutoff.DayNumber - observed.Value.DayNumber : null;

    private static string PlayerInputHash(FrozenMetadata metadata, CardProfileRecord profile, DateOnly cutoff,
        long playerId, long? annualCardId, string? annualResultHash) => CardStorageJson.Hash(new
        {
            contractVersion = ContractVersion(metadata), metadata.Source.SourceId, metadata.Source.SourceHash, metadata.Source.SnapshotId,
            referencePublicationId = metadata.Reference.PublicationId, referenceManifestHash = metadata.Reference.ManifestHash,
            profile.ProfileHash, profile.Version, profile.CalculatorVersion, AsOfDateExclusive = cutoff, PlayerId = playerId,
            AnnualCardId = annualCardId, annualDependencyHash = annualResultHash ?? CardStorageJson.MissingAnnualHash
        });

    private static void ValidateWindow(CardWindowSummary window, int size, IReadOnlyList<HistoricalCardSourceGameRecord> included, DateOnly cutoff)
    {
        var roster = included.Take(size == 0 ? included.Count : size).ToArray();
        var gameDates = included.ToDictionary(x => x.GameId, x => x.GameDate);
        if (window.WindowSize != (size == 0 ? (int?)null : size) || window.HalfLife != (size == 0 ? (int?)null : size)
            || window.GamesObserved != roster.Length || window.GamesPlayed != window.PlayedGameIds.Count
            || !window.RosterGameIds.SequenceEqual(roster.Select(x => x.GameId))
            || window.PlayedGameIds.Distinct().Count() != window.PlayedGameIds.Count
            || window.PlayedGameIds.Any(x => !gameDates.ContainsKey(x))
            || window.FirstObservedDate != (roster.Length == 0 ? (DateOnly?)null : roster.Min(x => x.GameDate))
            || window.LatestObservedDate != (roster.Length == 0 ? (DateOnly?)null : roster.Max(x => x.GameDate))
            || window.LatestPlayedDate != (window.PlayedGameIds.Count == 0 ? (DateOnly?)null : window.PlayedGameIds.Max(x => gameDates[x]))
            || window.LatestObservedDate >= cutoff || window.LatestPlayedDate >= cutoff
            || window.Halves.Count != 2 || !window.Halves.ContainsKey(CardScope.H1) || !window.Halves.ContainsKey(CardScope.H2))
            throw new ArgumentException("Calculated window membership or dates do not match the frozen prefix.");
        foreach (var pair in window.Halves)
        {
            var half = pair.Value;
            if (half.Scope != pair.Key || !half.Metrics.Keys.Order().SequenceEqual(MetricKeys.Order())
                || !half.Ratios.Keys.Order().SequenceEqual(RatioKeys.Order())
                || !half.Shooting.Keys.Order().SequenceEqual(new[] { "fg2", "fg3", "ft" })
                || half.Shooting.Values.Any(x => x.PriorAttempts != CardCalculationProfile.ShotPriorAttempts))
                throw new ArgumentException("Calculated half does not match the approved typed metric contract.");
        }
    }

    private static HistoricalPlayerWindowHalfRecord Half(int size, CardScopeSummary half) => new()
    {
        WindowSize = checked((short)size), Scope = half.Scope.ToString(),
        SecondsPlayed = Metric(half.Metrics["secondsPlayed"]), MinutesPlayed = Metric(half.Metrics["minutesPlayed"]),
        Fgm = Metric(half.Metrics["fgm"]), Fga = Metric(half.Metrics["fga"]),
        Fg2m = Metric(half.Metrics["fg2m"]), Fg2a = Metric(half.Metrics["fg2a"]),
        Fg3m = Metric(half.Metrics["fg3m"]), Fg3a = Metric(half.Metrics["fg3a"]),
        Ftm = Metric(half.Metrics["ftm"]), Fta = Metric(half.Metrics["fta"]),
        Orb = Metric(half.Metrics["orb"]), Drb = Metric(half.Metrics["drb"]), Trb = Metric(half.Metrics["trb"]),
        Ast = Metric(half.Metrics["ast"]), Stl = Metric(half.Metrics["stl"]), Blk = Metric(half.Metrics["blk"]),
        Tov = Metric(half.Metrics["tov"]), Pf = Metric(half.Metrics["pf"]), Pts = Metric(half.Metrics["pts"]),
        RosterMinutesPlayed = Metric(half.Metrics["rosterMinutesPlayed"]),
        Ft = Shooting(half.Shooting["ft"]), Fg2 = Shooting(half.Shooting["fg2"]), Fg3 = Shooting(half.Shooting["fg3"]),
        Fg2AttemptShare = Ratio(half.Ratios["fg2AttemptShare"]), Fg3AttemptShare = Ratio(half.Ratios["fg3AttemptShare"]),
        FtAttemptRatio = Ratio(half.Ratios["ftAttemptRatio"]), Efg = Ratio(half.Ratios["efg"]), AstTov = Ratio(half.Ratios["astTov"]),
        CourtTimeShare = Ratio(half.Ratios["courtTimeShare"]), TeamFgaShare = Ratio(half.Ratios["teamFgaShare"]),
        TeamFtaShare = Ratio(half.Ratios["teamFtaShare"]), TeamFg3aShare = Ratio(half.Ratios["teamFg3aShare"]),
        IssuesJson = CardStorageJson.Write(half.Issues)
    };

    private static HistoricalMetricValues Metric(CardMetricSummary value) => new()
    {
        Total = value.Total, PerGame = value.PerGame, ValidGames = value.ValidGames, MissingGames = value.MissingGames,
        WeightedTotal = value.WeightedTotal, WeightedPerGame = value.WeightedPerGame,
        WeightSum = value.WeightSum, EffectiveGames = value.EffectiveGames
    };

    private static HistoricalRatioValues Ratio(CardRatioSummary value) => new()
    {
        Value = value.Value, WeightedValue = value.WeightedValue, Numerator = value.Numerator, Denominator = value.Denominator,
        WeightedNumerator = value.WeightedNumerator, WeightedDenominator = value.WeightedDenominator,
        ValidGames = value.ValidGames, MissingGames = value.MissingGames
    };

    private static HistoricalShootingValues Shooting(CardShootingSummary value) => new()
    {
        Raw = Ratio(value.Raw), SmoothedValue = value.SmoothedValue, AnnualReference = value.AnnualReference,
        AnnualOnly = value.AnnualOnly, MissingReason = value.MissingReason, PriorAttempts = value.PriorAttempts
    };

    private static string ResultHash(HistoricalPlayerDayRecord player, IEnumerable<HistoricalPlayerWindowRecord> windows,
        IEnumerable<HistoricalPlayerWindowHalfRecord> halves) => CardStorageJson.Hash(new
        {
            player.PlayerId, player.AnnualCardId, player.Status, player.IncludedPlayerGames, player.ExcludedPlayerGames,
            player.CoverageStatus, player.DaysSinceLastObservation, player.DaysSinceLastParticipation,
            issues = CardStorageJson.Canonicalize(player.IssuesJson), teamStints = CardStorageJson.Canonicalize(player.TeamStintsJson),
            windows = windows.OrderBy(x => x.WindowSize).ToArray(),
            halves = halves.OrderBy(x => x.WindowSize).ThenBy(x => x.Scope, StringComparer.Ordinal).Select(x => new
            {
                x.PlayerDayId, x.WindowSize, x.Scope, x.SecondsPlayed, x.MinutesPlayed, x.Fgm, x.Fga, x.Fg2m, x.Fg2a,
                x.Fg3m, x.Fg3a, x.Ftm, x.Fta, x.Orb, x.Drb, x.Trb, x.Ast, x.Stl, x.Blk, x.Tov, x.Pf, x.Pts,
                x.RosterMinutesPlayed, x.Ft, x.Fg2, x.Fg3, x.Fg2AttemptShare, x.Fg3AttemptShare, x.FtAttemptRatio,
                x.Efg, x.AstTov, x.CourtTimeShare, x.TeamFgaShare, x.TeamFtaShare, x.TeamFg3aShare,
                issues = CardStorageJson.Canonicalize(x.IssuesJson)
            }).ToArray()
        });
}

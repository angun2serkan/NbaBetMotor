namespace NbaBetMotor.Application.PlayerCards;

/// <summary>Versioned, fixed v1 parameters. Changing these requires a new calculation profile.</summary>
public static class CardCalculationProfile
{
    public const string SeasonVersion = "season-card-v3";
    public const string LegacyDailyVersion = "daily-state-v2";
    public const string DailyVersion = "daily-state-v3";
    public const string CalculatorVersion = "player-cards-calculator-v1";
    public const decimal ShotPriorAttempts = 20m;
    public static IReadOnlyList<int> WindowLengths { get; } = Array.AsReadOnly(new[] { 5, 10, 20 });
    public static bool IsSupportedSeasonVersion(string version) => version is "season-card-v1" or "season-card-v2" or SeasonVersion;
    public static bool IsSupportedDailyVersion(string version) => version is LegacyDailyVersion or DailyVersion;
}

/// <summary>Totals/means use only valid fields; missing observations are never coerced to zero.</summary>
public sealed record CardMetricSummary(decimal? Total, decimal? PerGame, int ValidGames, int MissingGames,
    decimal? WeightedTotal, decimal? WeightedPerGame, decimal WeightSum, decimal? EffectiveGames);

/// <summary>Each numerator and denominator comes from the very same valid game/half pairs.</summary>
public sealed record CardRatioSummary(decimal? Value, decimal? WeightedValue, decimal? Numerator,
    decimal? Denominator, decimal? WeightedNumerator, decimal? WeightedDenominator, int ValidGames,
    int MissingGames);

public sealed record CardShootingSummary(CardRatioSummary Raw, decimal? SmoothedValue,
    decimal? AnnualReference, bool AnnualOnly, string? MissingReason, decimal PriorAttempts);

public sealed record CardScopeSummary(CardScope Scope, IReadOnlyDictionary<string, CardMetricSummary> Metrics,
    IReadOnlyDictionary<string, CardShootingSummary> Shooting, IReadOnlyDictionary<string, CardRatioSummary> Ratios,
    IReadOnlyList<CardIssue> Issues);

/// <summary>Played-game and observed-roster windows have independent, explicitly reported bases.</summary>
public sealed record CardWindowSummary(int? WindowSize, int? HalfLife, int GamesObserved, int GamesPlayed,
    int GamesParticipationKnown, IReadOnlyList<long> PlayedGameIds, IReadOnlyList<long> RosterGameIds,
    DateOnly? FirstObservedDate, DateOnly? LatestObservedDate, DateOnly? LatestPlayedDate,
    CardRatioSummary Participation, CardRatioSummary StarterFrequency,
    IReadOnlyDictionary<CardScope, CardScopeSummary> Halves, CardRatioSummary H2TimeShare);

public sealed record CardTeamStint(int Sequence, long FranchiseId, IReadOnlyList<long> TeamSeasonIds,
    DateOnly FirstObservedDate, DateOnly LastObservedDate, int GamesObserved, int GamesPlayed);

/// <summary>Differences describe observed windows, not causal improvement or a fitted forecast.</summary>
public sealed record CardWindowDifference(int ShortWindow, int LongWindow, CardScope? Scope, string MetricKey,
    string ValueKind, decimal? ShortValue, decimal? LongValue, decimal? Difference,
    decimal? RelativeDifference, string Status);

public sealed record SeasonCardResult(long PlayerId, int SeasonEndYear, string ProfileVersion,
    string CalculatorVersion, bool IsSeasonClosed, string Status, CardWindowSummary Summary,
    IReadOnlyList<CardTeamStint> TeamStints, IReadOnlyList<CardIssue> Issues, CardSeasonCoverage? Coverage = null);

public sealed record CardSeasonCoverage(string ReviewPolicy, int SeasonGameCount, int IncludedSeasonGameCount,
    int ExcludedSeasonGameCount, int IncludedPlayerGames, int ExcludedPlayerGames,
    IReadOnlyList<long> ExcludedPlayerGameIds, string Status);

public sealed record DailyStateResult(long PlayerId, int TargetSeasonEndYear, DateOnly AsOfDateExclusive,
    string ProfileVersion, string CalculatorVersion, string Status, string ReferenceStatus,
    int? ReferenceSeasonEndYear, CardWindowSummary SeasonToDate,
    IReadOnlyDictionary<int, CardWindowSummary> Windows, IReadOnlyList<CardWindowDifference> Differences,
    IReadOnlyList<CardTeamStint> TeamStints, IReadOnlyList<CardIssue> Issues,
    int? DaysSinceLastObservation, int? DaysSinceLastParticipation, CardSeasonCoverage? Coverage = null);

public sealed record CardSeasonDifference(int FromSeasonEndYear, int ToSeasonEndYear, CardScope? Scope,
    string MetricKey, string ValueKind, decimal? FromValue, decimal? ToValue,
    decimal? Difference, decimal? RelativeDifference);

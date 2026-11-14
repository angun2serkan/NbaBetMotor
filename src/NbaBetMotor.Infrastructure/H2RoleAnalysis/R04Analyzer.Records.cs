namespace NbaBetMotor.Infrastructure.H2RoleAnalysis;

public sealed record R04Distribution(int Observations, int Valid, int Missing,
    double? MeanSeconds, double? MedianSeconds, double? P25Seconds, double? P75Seconds,
    int? MinSeconds, int? MaxSeconds, double? SdSeconds, int Played, double? PlayRate, double? MeanWhenPlayedSeconds);

public sealed record R04Cohort(string Status, int Matched, int Valid, int MissingH2,
    double? ExpectedH2Seconds, R04Distribution? Distribution);

public sealed record R04Window(int Size, R04Distribution H1, R04Distribution H2);

public sealed record R04Point(long GameId, DateOnly GameDate, long TeamSeasonId, string? TeamName,
    string Role, string? PrimaryPosition, bool? IsStarter, string Context, bool? LeaderH1Zero,
    int? H1Seconds, int? H2Seconds, bool H1Match, bool ConditionMatch);

public sealed record R04PlayerRow(long PlayerId, string PlayerName, long TeamSeasonId, string? TeamName,
    string Role, string? PrimaryPosition, int? Rank, bool? IsStarter, int? H1Seconds, int? H2Seconds,
    string Context, long? LeaderPlayerId, bool? LeaderH1Zero, int Matches, double? ExpectedH2Seconds, string Status);

public sealed record R04PlayerAnalysis(long GameId, int SeasonEndYear, DateOnly GameDate,
    R04PlayerRow Player, R04SourcePlacement[] Positions, R04SourceCard Card, R04Window[] Windows,
    R04Cohort Similar, R04Cohort? Present, R04Cohort? Absent, R04Point[] Points,
    int ToleranceSeconds, int MinGames);

public sealed record R04Team(long TeamSeasonId, string? TeamName, int? FirstSeconds, int? SecondSeconds,
    int? OtherSeconds, int? UnrankedSeconds, int? TotalSeconds, int? DeltaSeconds,
    int MissingTargets, string Status);

public sealed record R04FirstChoice(long TeamSeasonId, string? TeamName, string PositionCode,
    long? PlayerId, string? PlayerName, string Status, int? H1Seconds, int? H2Seconds, bool? IsStarter);

public sealed record R04GameAnalysis(long GameId, int SeasonEndYear, DateOnly GameDate, string? HomeTeam,
    string? AwayTeam, bool IsScored, R04Team[] Teams, R04PlayerRow[] Players, R04FirstChoice[] FirstChoices);

public sealed record R04RoleCoverage(string Role, int PlayerGames, int Covered, int LowSupport, int NoMatches,
    int MissingH1, int UnknownContext);

public sealed record R04ContextCoverage(string Context, int PlayerGames, int Covered, int LowSupport,
    int NoMatches, int MissingH1, int UnknownContext);

public sealed record R04ObservedTotals(int Teams, long FirstSeconds, long SecondSeconds,
    long OtherSeconds, long UnrankedSeconds, long TotalSeconds, long DeltaSeconds, int MaxAbsoluteDeltaSeconds);

public sealed record R04TeamTotals(int Teams, int CompleteTeams, int OffBudgetTeams, int MissingTargetTeams,
    long FirstSeconds, long SecondSeconds, long OtherSeconds, long UnrankedSeconds, long TotalSeconds, R04ObservedTotals Observed);

public sealed record R04SeasonSummary(int SeasonEndYear, int Games, int HistoryOnlyGames, int PlayerGames, int Covered,
    R04RoleCoverage[] Roles, R04ContextCoverage[] SecondContexts, R04TeamTotals TeamTotals);

namespace NbaBetMotor.Infrastructure.H2RoleAnalysis;

public sealed record R04Game(long GameId, int SeasonEndYear, DateOnly GameDate, bool IsScored, string? ExclusionReason,
    long? HomeTeamSeasonId, long? AwayTeamSeasonId, string? HomeTeam, string? AwayTeam, R04SourceChart[] DepthCharts,
    R04SourcePlayer[] Players, R04SourceRoster[] UnlistedRoster);

public sealed record R04SourceChart(long TeamSeasonId, long? SourceVersionId, long? RevisionId, string Kind,
    R04SourcePlacement[] Placements);
public sealed record R04SourcePlacement(long PlayerId, string PositionCode, int Rank);
public sealed record R04SourcePlayer(long PlayerId, string PlayerName, long TeamSeasonId, bool? IsStarter,
    int? H1Seconds, int? H2Seconds, R04SourceCard Card, R04SourcePlacement[] Positions);
public sealed record R04SourceCard(string Source, DateOnly AsOfDateExclusive, R04SourceWindow? Annual, R04SourceWindow[] Windows);
public sealed record R04SourceWindow(int Size, int GamesObserved, int GamesPlayed, DateOnly? LatestObservedDate,
    decimal? H1SecondsPerGame, int H1ValidGames, int H1MissingGames,
    decimal? H2SecondsPerGame, int H2ValidGames, int H2MissingGames,
    decimal? H1WeightedSecondsPerGame, decimal? H2WeightedSecondsPerGame);
public sealed record R04SourceRoster(long TeamSeasonId, long PlayerId, string PlayerName);

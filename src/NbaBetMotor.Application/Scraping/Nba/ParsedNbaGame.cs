namespace NbaBetMotor.Application.Scraping.Nba;

/// <summary>Verified NBA page data before any canonical database identities are resolved.</summary>
public sealed record ParsedNbaGame(
    string SourceGameId,
    short SeasonEndYear,
    DateOnly GameDate,
    DateTimeOffset ScheduledStartAt,
    string GameType,
    int OvertimeCount,
    int? Attendance,
    int? ElapsedSeconds,
    ParsedNbaTeam AwayTeam,
    ParsedNbaTeam HomeTeam,
    IReadOnlyList<ParsedNbaWarning> Warnings)
{
    public bool NeutralSite { get; init; }
}

public sealed record ParsedNbaTeam(
    string SourceTeamId,
    string Tricode,
    string City,
    string Name,
    int Score,
    IReadOnlyList<ParsedNbaPeriod> Periods,
    IReadOnlyList<ParsedNbaPlayer> Players,
    NbaBasicStatistics Statistics);

public sealed record ParsedNbaPeriod(short Period, int Score);

public sealed record ParsedNbaPlayer(
    string SourcePlayerId,
    string FirstName,
    string FamilyName,
    string PlayerSlug,
    string Position,
    string Comment,
    string ParticipationStatus,
    bool? IsStarter,
    NbaBasicStatistics? Statistics)
{
    public string FullName => string.Join(" ", new[] { FirstName, FamilyName }.Where(value => value.Length > 0));
}

/// <summary>Nullable source counts: absent values are never replaced with inferred zeros.</summary>
public sealed record NbaBasicStatistics
{
    public int? SecondsPlayed { get; init; }
    public int? Fgm { get; init; }
    public int? Fga { get; init; }
    public int? Fg3m { get; init; }
    public int? Fg3a { get; init; }
    public int? Ftm { get; init; }
    public int? Fta { get; init; }
    public int? Orb { get; init; }
    public int? Drb { get; init; }
    public int? Trb { get; init; }
    public int? Ast { get; init; }
    public int? Stl { get; init; }
    public int? Blk { get; init; }
    public int? Tov { get; init; }
    public int? Pf { get; init; }
    public int? Pts { get; init; }
    public int? PlusMinus { get; init; }
}

public sealed record ParsedNbaWarning(
    string SourceTeamId,
    string? SourcePlayerId,
    string Statistic,
    string SourceStatistic,
    string RawValue,
    string Reason);

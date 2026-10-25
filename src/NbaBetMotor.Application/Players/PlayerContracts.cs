namespace NbaBetMotor.Application.Players;

public sealed record PlayerListFilter(string? Search = null, int? SeasonEndYear = null,
    long? TeamSeasonId = null, int Page = 1, int PageSize = 25);
public sealed record PlayerGamePageFilter(long? TeamSeasonId = null, int Page = 1, int PageSize = 10);
public sealed record PlayerSeasonOption(short SeasonEndYear, string Label, bool HasGames, bool HasDepthChart);
public sealed record PlayerTeamOption(long TeamSeasonId, long FranchiseId, string Name, string? Code, short SeasonEndYear);

/// <summary>Observed source membership, not a claim that an old game or a manually moved card defines the current club.</summary>
public sealed record PlayerTeamAssociation(long TeamSeasonId, long FranchiseId, string Name, string? Code,
    short SeasonEndYear, bool HasGames, bool HasDepthChart, IReadOnlyList<string> Positions,
    string? DepthChartProvider, DateTimeOffset? DepthChartFetchedAt);

public sealed record PlayerListItem(long PlayerId, string FullName, string? BrefPlayerId,
    IReadOnlyList<PlayerTeamAssociation> Teams, IReadOnlyList<string> Positions);
public sealed record PlayerListResponse(short DefaultSeasonEndYear, short SelectedSeasonEndYear,
    IReadOnlyList<PlayerSeasonOption> AvailableSeasons, IReadOnlyList<PlayerTeamOption> AvailableTeams,
    IReadOnlyList<PlayerListItem> Items, int Total, int Page, int PageSize);

public sealed record PlayerIdentity(long PlayerId, string FullName, string? BrefPlayerId, DateOnly? BirthDate,
    decimal? HeightCm, decimal? ListedWeightKg, string? Shoots);

/// <summary>Percentages are ratios from 0 to 1. Missing contributing fields stay null; zero attempts have no percentage.</summary>
public sealed record PlayerPerformanceSummary
{
    public long GamesPlayed { get; init; }
    public long? GamesStarted { get; init; }
    public long GamesWithBasicBoxscore { get; init; }
    public long GamesMissingBasicBoxscore { get; init; }
    public bool AllBasicRowsPresent { get; init; }
    public long? SecondsPlayed { get; init; }
    public long? Fgm { get; init; }
    public long? Fga { get; init; }
    public long? Fg3m { get; init; }
    public long? Fg3a { get; init; }
    public long? Ftm { get; init; }
    public long? Fta { get; init; }
    public long? Orb { get; init; }
    public long? Drb { get; init; }
    public long? Trb { get; init; }
    public long? Ast { get; init; }
    public long? Stl { get; init; }
    public long? Blk { get; init; }
    public long? Tov { get; init; }
    public long? Pf { get; init; }
    public long? Pts { get; init; }
    public long? PlusMinus { get; init; }
    public decimal? MinutesPerGame { get; init; }
    public decimal? FgmPerGame { get; init; }
    public decimal? FgaPerGame { get; init; }
    public decimal? Fg3mPerGame { get; init; }
    public decimal? Fg3aPerGame { get; init; }
    public decimal? FtmPerGame { get; init; }
    public decimal? FtaPerGame { get; init; }
    public decimal? OrbPerGame { get; init; }
    public decimal? DrbPerGame { get; init; }
    public decimal? TrbPerGame { get; init; }
    public decimal? AstPerGame { get; init; }
    public decimal? StlPerGame { get; init; }
    public decimal? BlkPerGame { get; init; }
    public decimal? TovPerGame { get; init; }
    public decimal? PfPerGame { get; init; }
    public decimal? PtsPerGame { get; init; }
    public decimal? FgPct { get; init; }
    public decimal? Fg3Pct { get; init; }
    public decimal? FtPct { get; init; }
}

public sealed record PlayerGameLogItem(long GameId, DateOnly GameDate, long TeamSeasonId, string TeamName,
    string? TeamCode, long OpponentTeamSeasonId, string OpponentName, string? Side, bool NeutralSite,
    string ParticipationStatus, string? StatusRaw, bool? IsStarter, bool HasBasicBoxscore,
    string? BasicCoverageState, int? SecondsPlayed, int? Fgm, int? Fga, int? Fg3m, int? Fg3a,
    int? Ftm, int? Fta, int? Orb, int? Drb, int? Trb, int? Ast, int? Stl, int? Blk, int? Tov,
    int? Pf, int? Pts, int? PlusMinus, decimal? FgPct, decimal? Fg3Pct, decimal? FtPct,
    long? ReviewId, string? ReviewStatus);
public sealed record PlayerGameLogPage(IReadOnlyList<PlayerGameLogItem> Items, int Total, int Page, int PageSize);
public sealed record PlayerSeasonHistoryItem(short SeasonEndYear, string Label, PlayerPerformanceSummary Summary);

/// <summary>One consistent read for all selected-season sections. Career history always covers all teams.</summary>
public sealed record PlayerSeasonResponse(PlayerIdentity Player, short DefaultSeasonEndYear, short SelectedSeasonEndYear,
    long? SelectedTeamSeasonId, IReadOnlyList<PlayerSeasonOption> AvailableSeasons,
    IReadOnlyList<PlayerTeamOption> AvailableTeams, IReadOnlyList<PlayerTeamAssociation> Teams,
    IReadOnlyList<string> Positions, PlayerPerformanceSummary SeasonSummary, PlayerPerformanceSummary Last5,
    PlayerPerformanceSummary Last10, PlayerGameLogPage GameLog, IReadOnlyList<PlayerSeasonHistoryItem> SeasonHistory,
    DateTimeOffset CalculatedAt, DateOnly? LatestGameDate);

public interface IPlayerQueryService
{
    Task<PlayerListResponse> ListAsync(PlayerListFilter filter, CancellationToken cancellationToken = default);
    Task<PlayerSeasonResponse> GetSeasonAsync(long playerId, int seasonEndYear, PlayerGamePageFilter filter,
        CancellationToken cancellationToken = default);
}

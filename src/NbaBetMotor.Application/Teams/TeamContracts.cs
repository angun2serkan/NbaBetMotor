using NbaBetMotor.Application.DepthCharts;

namespace NbaBetMotor.Application.Teams;

/// <summary>The franchise is stable across seasons; the team-season identifies the selected roster and games.</summary>
public sealed record TeamListItem(long FranchiseId, long TeamSeasonId, string Name, string? BrefCode, short SeasonEndYear);
public sealed record TeamListResponse(short DefaultSeasonEndYear, IReadOnlyList<TeamListItem> Items);
public sealed record TeamSeasonOption(long TeamSeasonId, short SeasonEndYear, string Label, string TeamName,
    bool HasDepthChart, bool HasGames);

public sealed record TeamGamePageFilter(int Page = 1, int PageSize = 5);
public sealed record TeamGameListItem(long GameId, DateOnly GameDate, string Status,
    long? OpponentFranchiseId, long? OpponentTeamSeasonId, string? OpponentName, string? OpponentBrefCode,
    string Side, int? TeamScore, int? OpponentScore, string? Result, int? OvertimeCount,
    string DataStatus, long? ReviewId, string? ReviewStatus)
{
    public IReadOnlyList<string> Sources { get; init; } = [];
}

public sealed record TeamGameListPage(IReadOnlyList<TeamGameListItem> Items, int Total, int Page, int PageSize);

/// <summary>A single team-season read keeps the chart and games on the same selected season.</summary>
public sealed record TeamSeasonResponse(TeamListItem Team, short DefaultSeasonEndYear, short SelectedSeasonEndYear,
    IReadOnlyList<TeamSeasonOption> AvailableSeasons, DepthChartLayoutResponse? DepthChart, TeamGameListPage Games);
public sealed record TeamSeasonSummaryResponse(TeamListItem Team, short DefaultSeasonEndYear, short SelectedSeasonEndYear,
    IReadOnlyList<TeamSeasonOption> AvailableSeasons);

public interface ITeamQueryService
{
    Task<TeamListResponse> ListAsync(CancellationToken cancellationToken = default);
    Task<TeamSeasonResponse> GetSeasonAsync(long franchiseId, int seasonEndYear, TeamGamePageFilter filter,
        CancellationToken cancellationToken = default);
    Task<TeamSeasonSummaryResponse> GetSeasonSummaryAsync(long franchiseId, int seasonEndYear,
        CancellationToken cancellationToken = default);
    Task<TeamGameListPage> GetSeasonGamesAsync(long franchiseId, int seasonEndYear, TeamGamePageFilter filter,
        CancellationToken cancellationToken = default);
}

/// <summary>Reusable exact-team game reads, independent of the team page's combined response.</summary>
public interface ITeamGameQueryService
{
    Task<TeamGameListPage> ListAsync(long teamSeasonId, TeamGamePageFilter filter,
        CancellationToken cancellationToken = default);
}

namespace NbaBetMotor.Application.Games.Models;

public sealed record BoxScoreListFilter(int? SeasonEndYear = null, string? Team = null,
    DateOnly? FromDate = null, DateOnly? ToDate = null, string? DataStatus = null,
    string? ReviewStatus = null, int Page = 1, int PageSize = 25, string? Provider = null);

/// <summary>One regular-season game; data availability describes effective full-game team basics.</summary>
public sealed record BoxScoreListItem(long GameId, string? BrefGameId, short SeasonEndYear,
    DateOnly GameDate, string Status, long? AwayTeamSeasonId, string? AwayTeam, string? AwayBrefCode,
    long? HomeTeamSeasonId, string? HomeTeam, string? HomeBrefCode, int? AwayScore, int? HomeScore,
    int? OvertimeCount, string DataStatus, long? ReviewId, string? ReviewStatus)
{
    public IReadOnlyList<string> Sources { get; init; } = [];
}

public sealed record BoxScoreListPage(IReadOnlyList<BoxScoreListItem> Items, int Total, int Page, int PageSize);

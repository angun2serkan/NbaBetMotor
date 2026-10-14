namespace NbaBetMotor.Infrastructure.DataAccess.Views;

/// <summary>Read-only projection of nba.v_regular_season_games.</summary>
public sealed class RegularSeasonGamesView
{
    public long? GameId { get; set; }
    public long? SeasonId { get; set; }
    public string? BrefGameId { get; set; }
    public string? SourceUrl { get; set; }
    public DateOnly? GameDate { get; set; }
    public DateTimeOffset? ScheduledStartAt { get; set; }
    public string? SourceStartTimeText { get; set; }
    public string? SourceStartTimezone { get; set; }
    public string? Status { get; set; }
    public string? GameType { get; set; }
    public bool? CountsTowardRegularSeason { get; set; }
    public bool? NeutralSite { get; set; }
    public long? VenueId { get; set; }
    public int? Attendance { get; set; }
    public int? ElapsedSeconds { get; set; }
    public int? OvertimeCount { get; set; }
    public string? Notes { get; set; }
    public DateTimeOffset? CreatedAt { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
    public short? StartYear { get; set; }
    public short? EndYear { get; set; }
    public string? Label { get; set; }
    public long? HomeTeamSeasonId { get; set; }
    public int? HomeReportedScore { get; set; }
    public string? HomeTeamName { get; set; }
    public string? HomeTeamCode { get; set; }
    public long? AwayTeamSeasonId { get; set; }
    public int? AwayReportedScore { get; set; }
    public string? AwayTeamName { get; set; }
    public string? AwayTeamCode { get; set; }
    public string? VenueName { get; set; }
    public string? VenueCity { get; set; }
}

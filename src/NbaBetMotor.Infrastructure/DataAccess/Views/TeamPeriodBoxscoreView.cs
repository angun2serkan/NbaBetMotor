namespace NbaBetMotor.Infrastructure.DataAccess.Views;

/// <summary>Read-only projection of nba.v_team_period_boxscore.</summary>
public sealed class TeamPeriodBoxscoreView
{
    public long? SeasonId { get; set; }
    public string? SeasonLabel { get; set; }
    public long? GameId { get; set; }
    public DateOnly? GameDate { get; set; }
    public string? BrefGameId { get; set; }
    public string? SourceUrl { get; set; }
    public int? OvertimeCount { get; set; }
    public long? TeamSeasonId { get; set; }
    public string? TeamName { get; set; }
    public string? TeamCode { get; set; }
    public string? Side { get; set; }
    public long? OpponentTeamSeasonId { get; set; }
    public short? ScopeNo { get; set; }
    public string? ScopeLabel { get; set; }
    public int? DurationSeconds { get; set; }
    public bool? HasBasicBoxscore { get; set; }
    public bool? HasLineScore { get; set; }
    public string? BasicCoverageState { get; set; }
    public string? LineScoreCoverageState { get; set; }
    public long? SourceSnapshotId { get; set; }
    public long? LineScoreSnapshotId { get; set; }
    public int? LineScorePts { get; set; }
    public int? Score { get; set; }
    public int? SecondsPlayed { get; set; }
    public int? Fgm { get; set; }
    public int? Fga { get; set; }
    public int? Fg3m { get; set; }
    public int? Fg3a { get; set; }
    public int? Ftm { get; set; }
    public int? Fta { get; set; }
    public int? Orb { get; set; }
    public int? Drb { get; set; }
    public int? Trb { get; set; }
    public int? Ast { get; set; }
    public int? Stl { get; set; }
    public int? Blk { get; set; }
    public int? Tov { get; set; }
    public int? Pf { get; set; }
    public int? Pts { get; set; }
    public decimal? FgPct { get; set; }
    public decimal? Fg3Pct { get; set; }
    public decimal? FtPct { get; set; }
    public int? Fg2m { get; set; }
    public int? Fg2a { get; set; }
    public decimal? Fg2Pct { get; set; }
    public decimal? EfgPct { get; set; }
    public decimal? SourcePace { get; set; }
    public decimal? SourceEfgRatio { get; set; }
    public decimal? SourceTovRatio { get; set; }
    public decimal? SourceOrbRatio { get; set; }
    public decimal? SourceFtPerFga { get; set; }
    public decimal? SourceOffensiveRating { get; set; }
    public decimal? SourceDefensiveRating { get; set; }
    public decimal? SourcePossessionsEstimate { get; set; }
}

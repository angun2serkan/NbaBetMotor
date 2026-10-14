namespace NbaBetMotor.Infrastructure.DataAccess.Views;

/// <summary>Read-only projection of nba.v_team_season_period_stats.</summary>
public sealed class TeamSeasonPeriodStatsView
{
    public long? SeasonId { get; set; }
    public string? SeasonLabel { get; set; }
    public long? TeamSeasonId { get; set; }
    public string? TeamName { get; set; }
    public string? TeamCode { get; set; }
    public short? ScopeNo { get; set; }
    public string? ScopeLabel { get; set; }
    public long? GamesWithThisPeriod { get; set; }
    public long? BasicRowsAvailable { get; set; }
    public long? LineScoreRowsAvailable { get; set; }
    public long? PeriodsWithKnownScore { get; set; }
    public long? TotalScore { get; set; }
    public long? SecondsPlayed { get; set; }
    public long? Fgm { get; set; }
    public long? Fga { get; set; }
    public long? Fg3m { get; set; }
    public long? Fg3a { get; set; }
    public long? Ftm { get; set; }
    public long? Fta { get; set; }
    public long? Orb { get; set; }
    public long? Drb { get; set; }
    public long? Trb { get; set; }
    public long? Ast { get; set; }
    public long? Stl { get; set; }
    public long? Blk { get; set; }
    public long? Tov { get; set; }
    public long? Pf { get; set; }
    public long? Pts { get; set; }
    public decimal? ScorePerPeriod { get; set; }
    public decimal? BoxscorePtsPerPeriod { get; set; }
    public decimal? FgPct { get; set; }
    public decimal? Fg3Pct { get; set; }
    public decimal? FtPct { get; set; }
    public long? Fg2m { get; set; }
    public long? Fg2a { get; set; }
    public decimal? Fg2Pct { get; set; }
    public decimal? EfgPct { get; set; }
}

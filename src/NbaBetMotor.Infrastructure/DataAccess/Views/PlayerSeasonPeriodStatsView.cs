namespace NbaBetMotor.Infrastructure.DataAccess.Views;

/// <summary>Read-only projection of nba.v_player_season_period_stats.</summary>
public sealed class PlayerSeasonPeriodStatsView
{
    public long? SeasonId { get; set; }
    public string? SeasonLabel { get; set; }
    public long? PlayerId { get; set; }
    public string? BrefPlayerId { get; set; }
    public string? FullName { get; set; }
    public short? ScopeNo { get; set; }
    public string? ScopeLabel { get; set; }
    public long? GameAppearancesWithThisPeriod { get; set; }
    public long? BoxscoreRowsAvailable { get; set; }
    public long? BoxscoreRowsMissing { get; set; }
    public long? ObservedPeriodAppearances { get; set; }
    public long? ObservedPeriodNonappearances { get; set; }
    public long? PeriodParticipationUnknown { get; set; }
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
    public long? PtsAvailableRows { get; set; }
    public long? PtsObservedAppearances { get; set; }
    public decimal? PtsPerGameAppearanceWithPeriod { get; set; }
    public decimal? PtsPerAvailableBoxscore { get; set; }
    public decimal? PtsPerObservedPeriodAppearance { get; set; }
    public decimal? FgPct { get; set; }
    public decimal? Fg3Pct { get; set; }
    public decimal? FtPct { get; set; }
    public long? Fg2m { get; set; }
    public long? Fg2a { get; set; }
    public decimal? Fg2Pct { get; set; }
    public decimal? EfgPct { get; set; }
}

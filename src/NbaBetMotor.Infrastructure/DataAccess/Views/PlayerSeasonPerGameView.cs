namespace NbaBetMotor.Infrastructure.DataAccess.Views;

/// <summary>Read-only projection of nba.v_player_season_per_game.</summary>
public sealed class PlayerSeasonPerGameView
{
    public long? SeasonId { get; set; }
    public string? SeasonLabel { get; set; }
    public long? PlayerId { get; set; }
    public string? BrefPlayerId { get; set; }
    public string? FullName { get; set; }
    public long? GamesPlayed { get; set; }
    public long? GamesWithBasicBoxscore { get; set; }
    public long? GamesMissingBasicBoxscore { get; set; }
    public bool? AllBasicRowsPresent { get; set; }
    public long? GamesStarted { get; set; }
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
    public long? PlusMinus { get; set; }
    public decimal? FgPct { get; set; }
    public decimal? Fg3Pct { get; set; }
    public decimal? FtPct { get; set; }
    public long? Fg2m { get; set; }
    public long? Fg2a { get; set; }
    public decimal? Fg2Pct { get; set; }
    public decimal? EfgPct { get; set; }
    public decimal? MinutesPerGame { get; set; }
    public decimal? FgmPerGame { get; set; }
    public decimal? FgaPerGame { get; set; }
    public decimal? Fg3mPerGame { get; set; }
    public decimal? Fg3aPerGame { get; set; }
    public decimal? FtmPerGame { get; set; }
    public decimal? FtaPerGame { get; set; }
    public decimal? OrbPerGame { get; set; }
    public decimal? DrbPerGame { get; set; }
    public decimal? TrbPerGame { get; set; }
    public decimal? AstPerGame { get; set; }
    public decimal? StlPerGame { get; set; }
    public decimal? BlkPerGame { get; set; }
    public decimal? TovPerGame { get; set; }
    public decimal? PfPerGame { get; set; }
    public decimal? PtsPerGame { get; set; }
}

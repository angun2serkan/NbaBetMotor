namespace NbaBetMotor.Domain.Entities;

/// <summary>
/// Maps team_box_score_advanced; composite primary key: GameId, TeamSeasonId, ScopeNo.
/// Ratios use fractions; pace, ratings and possession estimates retain their source units.
/// </summary>
public sealed class TeamBoxScoreAdvanced
{
    public long GameId { get; set; }
    public long TeamSeasonId { get; set; }
    public short ScopeNo { get; set; }
    public decimal? Pace { get; set; }
    public decimal? EfgRatio { get; set; }
    public decimal? TovRatio { get; set; }
    public decimal? OrbRatio { get; set; }
    public decimal? FtPerFga { get; set; }
    public decimal? OffensiveRating { get; set; }
    public decimal? DefensiveRating { get; set; }
    public decimal? PossessionsEstimate { get; set; }
    public long SourceSnapshotId { get; set; }
}

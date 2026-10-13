namespace NbaBetMotor.Domain.Entities;

/// <summary>
/// Maps player_box_score_advanced; composite primary key: GameId, PlayerId, ScopeNo.
/// Ratios use fractions (0.331 for 33.1%); ratings retain their source units.
/// </summary>
public sealed class PlayerBoxScoreAdvanced
{
    public long GameId { get; set; }
    public long PlayerId { get; set; }
    public short ScopeNo { get; set; }
    public decimal? TsRatio { get; set; }
    public decimal? EfgRatio { get; set; }
    public decimal? ThreePaRate { get; set; }
    public decimal? FtRate { get; set; }
    public decimal? OrbRatio { get; set; }
    public decimal? DrbRatio { get; set; }
    public decimal? TrbRatio { get; set; }
    public decimal? AstRatio { get; set; }
    public decimal? StlRatio { get; set; }
    public decimal? BlkRatio { get; set; }
    public decimal? TovRatio { get; set; }
    public decimal? UsgRatio { get; set; }
    public decimal? OffensiveRating { get; set; }
    public decimal? DefensiveRating { get; set; }
    public decimal? Bpm { get; set; }
    public long SourceSnapshotId { get; set; }
}

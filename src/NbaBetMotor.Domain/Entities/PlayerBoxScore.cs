namespace NbaBetMotor.Domain.Entities;

/// <summary>
/// Maps player_box_scores; composite primary key: GameId, PlayerId, ScopeNo.
/// Nullable counts preserve unavailable source statistics.
/// </summary>
public sealed class PlayerBoxScore
{
    public long GameId { get; set; }
    public long PlayerId { get; set; }
    public long TeamSeasonId { get; set; }
    public short ScopeNo { get; set; }
    public bool? ParticipatedInScope { get; set; }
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
    public int? PlusMinus { get; set; }
    public decimal? GameScore { get; set; }
    public long SourceSnapshotId { get; set; }
}

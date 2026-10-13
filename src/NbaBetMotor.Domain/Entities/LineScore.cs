namespace NbaBetMotor.Domain.Entities;

/// <summary>Maps line_scores; composite primary key: GameId, TeamSeasonId, ScopeNo.</summary>
public sealed class LineScore
{
    public long GameId { get; set; }
    public long TeamSeasonId { get; set; }
    public short ScopeNo { get; set; }
    public int Pts { get; set; }
    public long SourceSnapshotId { get; set; }
}

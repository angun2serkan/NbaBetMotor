namespace NbaBetMotor.Domain.Entities;

/// <summary>One independently identifiable player card in an immutable layout revision.</summary>
public sealed class TeamDepthChartLayoutEntry
{
    public long RevisionId { get; set; }
    public Guid CardId { get; set; }
    public long PlayerId { get; set; }
    public required string PositionCode { get; set; }
    public int DisplayOrder { get; set; }
}

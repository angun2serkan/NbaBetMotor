using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Domain.Entities;

/// <summary>An immutable saved card layout, including reset revisions used as concurrency heads.</summary>
public sealed class TeamDepthChartLayoutRevision
{
    public long RevisionId { get; set; }
    public long TeamSeasonId { get; set; }
    public long BaseSourceVersionId { get; set; }
    public long? ParentRevisionId { get; set; }
    public string Kind { get; set; } = DepthChartLayoutKinds.Manual;
    public DateTimeOffset CreatedAt { get; set; }
}

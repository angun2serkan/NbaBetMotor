namespace NbaBetMotor.Domain.Entities;

/// <summary>The latest successfully published chart for a team-season.</summary>
public sealed class TeamDepthChart
{
    public long TeamSeasonId { get; set; }
    public long CurrentVersionId { get; set; }
    public long LastSuccessfulSnapshotId { get; set; }
    public long? CurrentLayoutRevisionId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

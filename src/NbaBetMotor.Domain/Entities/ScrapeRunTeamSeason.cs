using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Domain.Entities;

/// <summary>A permanently selected team-season and its result in a depth-chart run.</summary>
public sealed class ScrapeRunTeamSeason
{
    public long RunId { get; set; }
    public long TeamSeasonId { get; set; }
    public string Status { get; set; } = DepthChartTargetStatuses.Pending;
    public int Attempts { get; set; }
    public long? SourceSnapshotId { get; set; }
    public long? ResultVersionId { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorText { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
}

using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Domain.Entities;

/// <summary>A successfully parsed, immutable chart content version.</summary>
public sealed class TeamDepthChartVersion
{
    public long VersionId { get; set; }
    public long TeamSeasonId { get; set; }
    public long SourceSnapshotId { get; set; }
    public required string ParserVersion { get; set; }
    public required string ContentSha256 { get; set; }
    public string ChartKind { get; set; } = DepthChartKinds.SeasonSummary;
    public string WarningsJson { get; set; } = "[]";
    public DateTimeOffset CreatedAt { get; set; }
}

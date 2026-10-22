using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Domain.Entities;

/// <summary>Retains requested seasons and proof of complete team-catalog discovery.</summary>
public sealed class ScrapeRunSeason
{
    public long RunId { get; set; }
    public long SeasonId { get; set; }
    public string DiscoveryStatus { get; set; } = SeasonDiscoveryStatuses.Pending;
    public long? DiscoverySnapshotId { get; set; }
    public required string ParserVersion { get; set; }
    public int? ValidatedTeamCount { get; set; }
    public string? CatalogSha256 { get; set; }
    public long? CatalogSourceRunId { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorText { get; set; }
}

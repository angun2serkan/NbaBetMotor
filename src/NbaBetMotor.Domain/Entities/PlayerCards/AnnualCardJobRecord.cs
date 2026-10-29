namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>An explicitly requested completed-season batch; it has no previous-season dependency.</summary>
public sealed class AnnualCardJobRecord
{
    public long JobId { get; set; }
    public short SeasonEndYear { get; set; }
    public required string IdempotencyKey { get; set; }
    public long? ParentJobId { get; set; }
    public string Status { get; set; } = "queued";
    public string ReadinessStatus { get; set; } = "unknown";
    public long? SnapshotId { get; set; }
    public long? RunId { get; set; }
    public long? PublicationId { get; set; }
    public long? ExpectedHeadPublicationId { get; set; }
    public int? GameCount { get; set; }
    public int? PlayerCount { get; set; }
    public int? ExcludedGameCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
}

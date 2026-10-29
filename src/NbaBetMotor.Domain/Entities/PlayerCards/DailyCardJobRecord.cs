namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>A user-requested date range. Merely browsing cards never creates a job.</summary>
public sealed class DailyCardJobRecord
{
    public long JobId { get; set; }
    public short SeasonEndYear { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public long ReferencePublicationId { get; set; }
    public required string IdempotencyKey { get; set; }
    public long? ParentJobId { get; set; }
    public string Status { get; set; } = "queued";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class DailyCardJobDayRecord
{
    public long JobId { get; set; }
    public DateOnly AsOfDateExclusive { get; set; }
    public string Status { get; set; } = "queued";
    public long? SnapshotId { get; set; }
    public long? RunId { get; set; }
    public long? PublicationId { get; set; }
    public long? ExpectedHeadPublicationId { get; set; }
    public int? GameCount { get; set; }
    public int? PlayerCount { get; set; }
    public int? ExcludedGameCount { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
}

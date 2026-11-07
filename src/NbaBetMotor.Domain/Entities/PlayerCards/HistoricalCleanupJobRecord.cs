namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Retained cleanup evidence and a resumable checkpoint. No FK points at records being deleted.</summary>
public sealed class HistoricalCleanupJobRecord
{
    public Guid CleanupId { get; set; }
    public required string IdempotencyKey { get; set; }
    public long JobId { get; set; }
    public long? DatasetId { get; set; }
    public short SeasonEndYear { get; set; }
    public long[] JobIds { get; set; } = [];
    public string[] RequestKeyHashes { get; set; } = [];
    public required string ScopeFingerprint { get; set; }
    public required string ConfirmationText { get; set; }
    public required string ExpectedCounts { get; set; }
    public required string DeletedCounts { get; set; }
    public string? PreviousDatasetStatus { get; set; }
    public required string Status { get; set; }
    public required string Phase { get; set; }
    public required string Checkpoint { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? DestructiveStartedAt { get; set; }
    public DateTimeOffset? HeartbeatAt { get; set; }
    public string? LeaseOwner { get; set; }
    public DateTimeOffset? LeaseExpiresAt { get; set; }
    public long LeaseEpoch { get; set; }
    public int AttemptCount { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
    public long? AuthorizationTransactionId { get; set; }
    public int? AuthorizationBackendPid { get; set; }
    public string? AuthorizationOperation { get; set; }
}

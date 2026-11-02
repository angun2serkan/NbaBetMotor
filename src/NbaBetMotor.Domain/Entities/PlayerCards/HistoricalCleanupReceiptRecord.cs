namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Small immutable deletion evidence; deliberately has no FK to deleted rows or result payload.</summary>
public sealed class HistoricalCleanupReceiptRecord
{
    public Guid CleanupId { get; set; }
    public required string IdempotencyKey { get; set; }
    public long JobId { get; set; }
    public long? DatasetId { get; set; }
    public short SeasonEndYear { get; set; }
    public long[] JobIds { get; set; } = [];
    public string[] RequestKeyHashes { get; set; } = [];
    public required string ScopeFingerprint { get; set; }
    public required string CountsJson { get; set; }
    public long TransactionId { get; set; }
    public DateTimeOffset DeletedAt { get; set; }
}

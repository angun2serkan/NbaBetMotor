namespace NbaBetMotor.Application.PlayerCards.Historical;

public sealed record HistoricalCleanupCounts(int Jobs, int Datasets, long Days, long PlayerDays, long Windows, long Halves);

public sealed record HistoricalCleanupPreview(long JobId, int SeasonEndYear, long? DatasetId,
    IReadOnlyList<long> JobIds, HistoricalCleanupCounts Counts, bool CanDelete, IReadOnlyList<string> Blockers,
    string ScopeFingerprint, string ConfirmationText);

public sealed record DeleteHistoricalDatasetRequest(string IdempotencyKey, string ExpectedFingerprint, string Confirmation);

public sealed record HistoricalCleanupReceipt(Guid CleanupId, long JobId, long? DeletedDatasetId,
    IReadOnlyList<long> DeletedJobIds, HistoricalCleanupCounts Counts, DateTimeOffset DeletedAt, bool Reused = false);

public sealed class HistoricalCleanupConflictException(string message) : InvalidOperationException(message);

/// <summary>Persisted progress counts only committed deletions. The browser never owns execution.</summary>
public sealed record HistoricalCleanupJob(Guid CleanupId, long JobId, long? DatasetId, int SeasonEndYear,
    IReadOnlyList<long> JobIds, string IdempotencyKey, string ScopeFingerprint,
    HistoricalCleanupCounts ExpectedCounts, HistoricalCleanupCounts DeletedCounts, string Status, string Phase,
    DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt,
    DateTimeOffset? DestructiveStartedAt, DateTimeOffset? HeartbeatAt, DateTimeOffset? LeaseExpiresAt,
    long LeaseEpoch, string? LeaseOwner, int AttemptCount, string? ErrorCode, string? Message,
    bool CanPause, bool CanResume, bool CanCancel, HistoricalCleanupReceipt? Receipt,
    System.Text.Json.JsonElement? Checkpoint = null);

public sealed record HistoricalCleanupSubmission(HistoricalCleanupJob? Job, HistoricalCleanupReceipt? Receipt);

public sealed class HistoricalCleanupWorkerOptions
{
    public int BatchSize { get; set; } = 5000;
    public int LeaseSeconds { get; set; } = 60;
    public int BatchDelayMilliseconds { get; set; } = 100;
    public int IdleDelayMilliseconds { get; set; } = 1000;
}

public interface IHistoricalCleanupProcessor
{
    Task<HistoricalCleanupJob?> ClaimAsync(string owner, int leaseSeconds, CancellationToken token = default);
    Task<HistoricalCleanupJob> ProcessBatchAsync(Guid cleanupId, string owner, long epoch, int batchSize,
        int leaseSeconds, CancellationToken token = default);
    Task<HistoricalCleanupJob?> FailAsync(Guid cleanupId, string owner, long epoch, string code, string message,
        CancellationToken token = default);
}

/// <summary>Permanent deletion of the exact stopped unpublished scope confirmed by an explicit user action.</summary>
public interface IHistoricalDatasetCleanupService
{
    Task<HistoricalCleanupPreview> PreviewAsync(long jobId, CancellationToken cancellationToken = default);
    Task<HistoricalCleanupSubmission> EnqueueAsync(long jobId, DeleteHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default);
    Task<HistoricalCleanupJob> GetAsync(Guid cleanupId, CancellationToken token = default);
    Task<HistoricalCleanupSubmission> FindByRequestKeyAsync(string key, CancellationToken token = default);
    Task<IReadOnlyList<HistoricalCleanupJob>> ListAsync(int? seasonEndYear = null, long? datasetId = null,
        string? status = null, int limit = 100, CancellationToken token = default);
    Task<HistoricalCleanupJob> ControlAsync(Guid cleanupId, string action, CancellationToken token = default);
    /// <summary>Compatibility endpoint for completed receipts; never starts a synchronous deletion.</summary>
    Task<HistoricalCleanupReceipt> DeleteAsync(long jobId, DeleteHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default);
}

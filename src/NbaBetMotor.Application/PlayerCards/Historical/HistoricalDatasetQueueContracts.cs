namespace NbaBetMotor.Application.PlayerCards.Historical;

public sealed record EnqueueHistoricalDatasetRequest(int SeasonEndYear, long SourceId,
    long ReferencePublicationId, DateOnly FromDate, DateOnly ToDate, string IdempotencyKey);

public sealed record RetryHistoricalDatasetRequest(string IdempotencyKey);

public sealed record HistoricalDatasetJobInfo(long JobId, string IdempotencyKey, string Status,
    long? ParentJobId, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt, DateOnly? LastCompletedDate, string? ErrorCode,
    string? Message, HistoricalDatasetInfo Dataset);

/// <summary>Persists explicit requests and exposes cancellation/frozen retry; the shared host consumes queued work.</summary>
public interface IHistoricalDatasetQueue
{
    Task<HistoricalDatasetJobInfo> EnqueueAsync(EnqueueHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default);
    Task<HistoricalDatasetJobInfo> GetJobAsync(long jobId, CancellationToken cancellationToken = default);
    Task<HistoricalDatasetJobInfo> CancelAsync(long jobId, CancellationToken cancellationToken = default);
    Task<HistoricalDatasetJobInfo> RetryAsync(long jobId, RetryHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>Called only by the shared worker leader. Prepared results await the separate publication stage.</summary>
public interface IHistoricalDatasetJobProcessor
{
    Task RecoverAsync(CancellationToken cancellationToken);
    Task<long?> ProcessNextAsync(CancellationToken cancellationToken);
}

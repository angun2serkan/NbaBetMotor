namespace NbaBetMotor.Application.PlayerCards.Historical;

public sealed record EnqueueHistoricalDatasetRequest(int SeasonEndYear, long SourceId,
    long ReferencePublicationId, DateOnly FromDate, DateOnly ToDate, string IdempotencyKey);

public sealed record HistoricalDatasetJobInfo(long JobId, string IdempotencyKey, string Status,
    long? ParentJobId, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt,
    DateTimeOffset? CompletedAt, DateOnly? LastCompletedDate, string? ErrorCode,
    string? Message, HistoricalDatasetInfo Dataset);

/// <summary>Persists explicit preparation requests; never calculates, publishes or starts background production.</summary>
public interface IHistoricalDatasetQueue
{
    Task<HistoricalDatasetJobInfo> EnqueueAsync(EnqueueHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default);
    Task<HistoricalDatasetJobInfo> GetJobAsync(long jobId, CancellationToken cancellationToken = default);
}

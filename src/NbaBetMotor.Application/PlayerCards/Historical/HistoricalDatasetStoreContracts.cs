namespace NbaBetMotor.Application.PlayerCards.Historical;

public sealed record HistoricalDatasetDayInfo(DateOnly AsOfDateExclusive, string Status,
    int ExpectedPlayerCount, DateTimeOffset? ReadyAt);

public sealed record HistoricalDatasetInfo(long DatasetId, long SourceId, long ReferencePublicationId,
    long ProfileId, int SeasonEndYear, DateOnly FromDate, DateOnly ToDate, string DatasetHash,
    string Status, int ExpectedDayCount, long ExpectedPlayerDayCount,
    IReadOnlyList<HistoricalDatasetDayInfo> Days);

public sealed record HistoricalDatasetPrepareResult(HistoricalDatasetInfo Dataset, bool Reused);

public sealed record HistoricalDayWriteReceipt(long DatasetId, DateOnly AsOfDateExclusive,
    int PlayerCount, bool Reused);

/// <summary>Stores complete calculated days in an unpublished dataset; it does not schedule or publish work.</summary>
public interface IHistoricalPlayerDatasetStore
{
    Task<HistoricalDatasetPrepareResult> PrepareAsync(long sourceId, long referencePublicationId,
        DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken = default);
    /// <summary>Uses the caller's read-committed/repeatable-read/serializable transaction without committing it.</summary>
    Task<HistoricalDatasetPrepareResult> PrepareInCurrentTransactionAsync(long sourceId, long referencePublicationId,
        DateOnly fromDate, DateOnly toDate, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Transactional historical dataset preparation is not supported by this implementation.");
    Task<HistoricalDatasetInfo> GetAsync(long datasetId, CancellationToken cancellationToken = default);
    /// <summary>Reads within the caller's transaction without starting or committing one.</summary>
    Task<HistoricalDatasetInfo> GetInCurrentTransactionAsync(long datasetId, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("Transactional historical dataset reading is not supported by this implementation.");
    Task<HistoricalDayWriteReceipt> WriteDayAsync(long datasetId, HistoricalCalculatedDay day,
        CancellationToken cancellationToken = default);
    /// <summary>Fences writes by running job and commits the ready day and contiguous checkpoint together.</summary>
    Task<HistoricalDayWriteReceipt> WriteJobDayAsync(long jobId, HistoricalCalculatedDay day,
        CancellationToken cancellationToken = default) => throw new NotSupportedException("Owned historical day writes are not supported.");
}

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
    Task<HistoricalDatasetInfo> GetAsync(long datasetId, CancellationToken cancellationToken = default);
    Task<HistoricalDayWriteReceipt> WriteDayAsync(long datasetId, HistoricalCalculatedDay day,
        CancellationToken cancellationToken = default);
}

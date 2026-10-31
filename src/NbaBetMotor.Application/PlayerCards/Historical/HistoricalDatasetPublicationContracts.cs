namespace NbaBetMotor.Application.PlayerCards.Historical;

public sealed record HistoricalPublishedDay(DateOnly AsOfDateExclusive, int PlayerCount, string DayHash);

public sealed record HistoricalDatasetPublicationInfo(long DatasetId, long JobId, string ManifestHash,
    DateTimeOffset PublishedAt, int DayCount, long PlayerDayCount, IReadOnlyList<HistoricalPublishedDay> Days);

/// <summary>Publishes complete prepared results as one immutable dataset version; never calculates features.</summary>
public interface IHistoricalDatasetPublicationService
{
    Task<HistoricalDatasetPublicationInfo> PublishAsync(long jobId, CancellationToken cancellationToken = default);
    Task<HistoricalDatasetPublicationInfo> GetAsync(long datasetId, CancellationToken cancellationToken = default);
}

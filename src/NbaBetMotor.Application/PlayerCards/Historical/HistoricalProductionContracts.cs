namespace NbaBetMotor.Application.PlayerCards.Historical;

/// <summary>Queues capture of the exact source hash shown by preview, then preparation and publication.</summary>
public sealed record RefreshHistoricalSourceRequest(int SeasonEndYear, long ReferencePublicationId,
    DateOnly FromDate, DateOnly ToDate, string ExpectedSourceHash, string IdempotencyKey);

/// <summary>Management mutations support requests whose source/dataset have not been materialized yet.</summary>
public interface IHistoricalDatasetProductionQueue
{
    Task<long> EnqueueCaptureAsync(RefreshHistoricalSourceRequest request, CancellationToken token = default);
    Task<long> CancelRequestAsync(long jobId, CancellationToken token = default);
    Task<long> RetryRequestAsync(long jobId, RetryHistoricalDatasetRequest request, CancellationToken token = default);
}

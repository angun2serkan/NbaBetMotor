namespace NbaBetMotor.Application.PlayerCards.Historical;

public sealed record HistoricalCleanupCounts(int Jobs, int Datasets, long Days, long PlayerDays, long Windows, long Halves);

public sealed record HistoricalCleanupPreview(long JobId, int SeasonEndYear, long? DatasetId,
    IReadOnlyList<long> JobIds, HistoricalCleanupCounts Counts, bool CanDelete, IReadOnlyList<string> Blockers,
    string ScopeFingerprint, string ConfirmationText);

public sealed record DeleteHistoricalDatasetRequest(string IdempotencyKey, string ExpectedFingerprint, string Confirmation);

public sealed record HistoricalCleanupReceipt(Guid CleanupId, long JobId, long? DeletedDatasetId,
    IReadOnlyList<long> DeletedJobIds, HistoricalCleanupCounts Counts, DateTimeOffset DeletedAt, bool Reused = false);

public sealed class HistoricalCleanupConflictException(string message) : InvalidOperationException(message);

/// <summary>Permanent deletion of the exact stopped unpublished scope confirmed by an explicit user action.</summary>
public interface IHistoricalDatasetCleanupService
{
    Task<HistoricalCleanupPreview> PreviewAsync(long jobId, CancellationToken cancellationToken = default);
    Task<HistoricalCleanupReceipt> DeleteAsync(long jobId, DeleteHistoricalDatasetRequest request,
        CancellationToken cancellationToken = default);
}

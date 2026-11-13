namespace NbaBetMotor.Application.PlayerCards.Generation;

public sealed record StartDailyCardJobRequest(int TargetSeasonEndYear, DateOnly FromDate, DateOnly ToDate,
    long AnnualPublicationId, string IdempotencyKey);
public sealed record RetryDailyCardJobRequest(string IdempotencyKey);
public sealed record DailyCardReferenceOption(long PublicationId, int SeasonEndYear, int PlayerCount,
    string ProfileVersion, DateTimeOffset? PublishedAt);
public sealed record DailyCardSeasonOption(int SeasonEndYear, string Label, DateOnly MinDate, DateOnly MaxDate,
    DateOnly DefaultFromDate, IReadOnlyList<DailyCardReferenceOption> ReferencePublications);
public sealed record DailyCardManagementOptions(DateOnly Today, int MaxDays, IReadOnlyList<DailyCardSeasonOption> Seasons);
public sealed record DailyCardJobPreview(int TargetSeasonEndYear, DateOnly FromDate, DateOnly ToDate,
    long AnnualPublicationId, int DayCount, string Status, bool CanStart, int? GameCount, int? PlayerCount,
    int? ExcludedGameCount, string Message, IReadOnlyList<string> Warnings);
public sealed record DailyCardJobDayInfo(DateOnly AsOfDateExclusive, string Status, long? SnapshotId,
    long? RunId, long? PublicationId, int? GameCount, int? PlayerCount, int? ExcludedGameCount,
    int SucceededPlayers, int FailedPlayers, string? ErrorCode, string? Message);
public sealed record DailyCardJobInfo(long JobId, int TargetSeasonEndYear, DateOnly FromDate, DateOnly ToDate,
    long AnnualPublicationId, long? ParentJobId, string Status, DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt, int TotalDays, int SucceededDays, int FailedDays,
    bool CanCancel, bool CanRetry, IReadOnlyList<DailyCardJobDayInfo> Days);
public sealed record DailyCardBatchInfo(long PublicationId, int TargetSeasonEndYear, DateOnly AsOfDateExclusive,
    long? AnnualPublicationId, int PlayerCount, int ExcludedGameCount, DateTimeOffset? PublishedAt,
    string ProfileVersion, bool IsExactHead);
public sealed record DailyCardPlayerRow(long PlayerId, string Name, long DailyStateId, long? AnnualCardId,
    string Status, string ReferenceStatus, int GamesObserved, int GamesPlayed, int IssueCount);
public sealed record DailyCardBatchPlayers(long PublicationId, int TargetSeasonEndYear, DateOnly AsOfDateExclusive,
    long? AnnualPublicationId, int Page, int PageSize, int Total, IReadOnlyList<DailyCardPlayerRow> Items);
public sealed record DailyCardStateView(long StateId, long? AnnualCardId, long SnapshotId,
    DateTimeOffset CalculatedAt, string PlayerName, DailyStateResult Value, SeasonCardResult? AnnualReference);

public interface IDailyCardManagementService
{
    Task<DailyCardManagementOptions> GetOptionsAsync(CancellationToken token = default);
    Task<DailyCardJobPreview> PreviewAsync(int targetSeasonEndYear, DateOnly fromDate, DateOnly toDate,
        long annualPublicationId, CancellationToken token = default);
    Task<DailyCardJobInfo> StartAsync(StartDailyCardJobRequest request, CancellationToken token = default);
    Task<IReadOnlyList<DailyCardJobInfo>> GetJobsAsync(int limit = 25, CancellationToken token = default);
    Task<DailyCardJobInfo> GetJobAsync(long jobId, CancellationToken token = default);
    Task<DailyCardJobInfo> CancelAsync(long jobId, CancellationToken token = default);
    Task<DailyCardJobInfo> RetryAsync(long jobId, RetryDailyCardJobRequest request, CancellationToken token = default);
    Task<IReadOnlyList<DailyCardBatchInfo>> GetBatchesAsync(int targetSeasonEndYear, DateOnly? asOfDateExclusive = null,
        int limit = 50, CancellationToken token = default);
    Task<PlayerCardArchivePage<DailyCardBatchInfo>> GetPublicationsAsync(int targetSeasonEndYear,
        DateOnly? asOfDateExclusive = null, int page = 1, int pageSize = 25, CancellationToken token = default);
    Task<DailyCardBatchPlayers> GetBatchPlayersAsync(long publicationId, int page = 1, int pageSize = 25,
        CancellationToken token = default);
    Task<DailyCardStateView> GetStateAsync(long stateId, CancellationToken token = default, long? publicationId = null);
}

/// <summary>Only the separately elected worker claims/recover jobs explicitly queued by a user.</summary>
public interface IDailyCardJobProcessor
{
    Task RecoverAsync(CancellationToken token);
    Task<long?> ProcessNextAsync(CancellationToken token);
}

public sealed class DailyCardJobConflictException(string message) : InvalidOperationException(message);
public sealed class DailyCardWorkerUnavailableException : InvalidOperationException;

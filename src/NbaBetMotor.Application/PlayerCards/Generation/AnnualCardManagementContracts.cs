namespace NbaBetMotor.Application.PlayerCards.Generation;

public sealed record StartAnnualCardJobRequest(int SeasonEndYear, string IdempotencyKey);
public sealed record RetryAnnualCardJobRequest(string IdempotencyKey);
public sealed record AnnualCardSeasonOption(int SeasonEndYear, string Label, bool IsPastSeason,
    long? LatestPublicationId, int PublishedCardCount);
public sealed record AnnualCardManagementOptions(int CurrentSeasonEndYear, IReadOnlyList<AnnualCardSeasonOption> Seasons);
public sealed record AnnualCardJobPreview(int SeasonEndYear, string Status, bool CanStart,
    int? GameCount, int? PlayerCount, int? ExcludedGameCount, DateOnly? PostseasonStartsOn,
    long? ExistingPublicationId, string Message, IReadOnlyList<string> Warnings);
public sealed record AnnualCardJobInfo(long JobId, int SeasonEndYear, long? ParentJobId,
    string Status, string ReadinessStatus, long? SnapshotId, long? RunId, long? PublicationId,
    int? GameCount, int? PlayerCount, int? ExcludedGameCount, int SucceededPlayers, int FailedPlayers,
    DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt,
    string? ErrorCode, string? Message, bool CanCancel, bool CanRetry);
public sealed record AnnualCardBatchInfo(long PublicationId, int SeasonEndYear, int PlayerCount,
    int ExcludedGameCount, string ProfileVersion, DateTimeOffset? PublishedAt, bool IsExactHead);
public sealed record AnnualCardPlayerRow(long PlayerId, string Name, long AnnualCardId, string Status,
    int GamesObserved, int GamesPlayed, int IssueCount);
public sealed record AnnualCardBatchPlayers(long PublicationId, int SeasonEndYear, int Page,
    int PageSize, int Total, IReadOnlyList<AnnualCardPlayerRow> Items);
public sealed record AnnualCardView(long CardId, long SnapshotId, DateTimeOffset CalculatedAt,
    string PlayerName, SeasonCardResult Value);

public interface IAnnualCardManagementService
{
    Task<AnnualCardManagementOptions> GetOptionsAsync(CancellationToken token = default);
    Task<AnnualCardJobPreview> PreviewAsync(int seasonEndYear, CancellationToken token = default);
    Task<AnnualCardJobInfo> StartAsync(StartAnnualCardJobRequest request, CancellationToken token = default);
    Task<IReadOnlyList<AnnualCardJobInfo>> GetJobsAsync(int limit = 25, CancellationToken token = default);
    Task<AnnualCardJobInfo> GetJobAsync(long jobId, CancellationToken token = default);
    Task<AnnualCardJobInfo> CancelAsync(long jobId, CancellationToken token = default);
    Task<AnnualCardJobInfo> RetryAsync(long jobId, RetryAnnualCardJobRequest request, CancellationToken token = default);
    Task<IReadOnlyList<AnnualCardBatchInfo>> GetBatchesAsync(int seasonEndYear, int limit = 50,
        CancellationToken token = default);
    Task<PlayerCardArchivePage<AnnualCardBatchInfo>> GetPublicationsAsync(int seasonEndYear, int page = 1,
        int pageSize = 25, CancellationToken token = default);
    Task<AnnualCardBatchPlayers> GetBatchPlayersAsync(long publicationId, int page = 1, int pageSize = 25,
        CancellationToken token = default);
    Task<AnnualCardView> GetCardAsync(long cardId, CancellationToken token = default, long? publicationId = null);
}

public interface IAnnualCardJobProcessor
{
    Task RecoverAsync(CancellationToken token);
    Task<long?> ProcessNextAsync(CancellationToken token);
}

public sealed class SeasonCardSourceNotReadyException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}

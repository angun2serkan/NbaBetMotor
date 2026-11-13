namespace NbaBetMotor.Application.DepthCharts;

public sealed record StartDepthChartRequest(short[] SeasonEndYears, bool ForceRefresh = false,
    string Provider = "basketball_reference");
public sealed record RetryDepthChartRequest(long? TeamSeasonId = null, short? SeasonEndYear = null);
public sealed record DepthChartAcceptedResponse(long RunId, string Status);
public sealed record DepthChartPage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);
public sealed record DepthChartDiscoveryResponse(short SeasonEndYear, string DiscoveryStatus,
    long? DiscoverySnapshotId, int? ValidatedTeamCount, long? CatalogSourceRunId,
    string? ErrorCode, string? ErrorText, DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt);
public sealed record DepthChartCoverageResponse(long SeasonId, short SeasonEndYear, string SeasonLabel,
    int BoxScoreTeamCount, int KnownTeamCount, string CatalogStatus, long? CatalogSnapshotId,
    DateTimeOffset? CatalogValidatedAt, int? ExpectedTeamCount, int ChartCount,
    DepthChartDiscoveryResponse? LastDiscovery, string Provider = "basketball_reference");
public sealed record DepthChartAttemptResponse(long RunId, string Status, int Attempts,
    long? SourceSnapshotId, long? ResultVersionId, string? ErrorCode, string? ErrorText,
    DateTimeOffset? StartedAt, DateTimeOffset? FinishedAt);
public sealed record DepthChartTeamResponse(long TeamSeasonId, short SeasonEndYear, string TeamName,
    string? BrefCode, bool HasChart, long? CurrentVersionId, int PlayerCount,
    DateTimeOffset? LastSuccessfulFetchedAt, DepthChartAttemptResponse? LastAttempt,
    string Provider = "basketball_reference", string? SourceUrl = null);
public sealed record DepthChartEntryResponse(string PositionCode, short SourceOrder, long PlayerId,
    string? PlayerBrefId, string PlayerName, string PositionRaw, decimal? MinutesPlayed,
    decimal? PointsPerGame, decimal? ReboundsPerGame, decimal? AssistsPerGame, decimal? WinShares,
    string? SourceStatsRaw);
public sealed record DepthChartVersionResponse(long VersionId, string ParserVersion, string ContentSha256,
    string ChartKind, DateTimeOffset CreatedAt, long SourceSnapshotId,
    string Provider = "basketball_reference", string? SourceUrl = null, DateTimeOffset? FetchedAt = null);
public sealed record DepthChartSourceResponse(long SnapshotId, string Url, DateTimeOffset FetchedAt,
    short? HttpStatus, string? ErrorText, string Provider = "basketball_reference");
public sealed record DepthChartDetailResponse(DepthChartTeamResponse Team,
    DepthChartVersionResponse Version, IReadOnlyList<DepthChartEntryResponse> Entries,
    IReadOnlyList<DepthChartWarning> Warnings, DepthChartSourceResponse Source,
    DepthChartSourceResponse LastSuccessfulSource);
public sealed record DepthChartProgress(int TotalSeasons, int DiscoveredSeasons, int FailedDiscoverySeasons,
    short? CurrentSeasonEndYear, int KnownTargets, int? TotalTargets, int SavedTargets,
    int UnchangedTargets, int SkippedTargets, int FailedTargets, long? CurrentTeamSeasonId,
    string Stage, bool CanCancel, string ExecutionState);
public sealed record DepthChartRunResponse(long RunId, string JobType, string Status, string ParserVersion,
    bool ForceRefresh, long? ParentRunId, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    string? ErrorText, DepthChartProgress Progress, IReadOnlyList<DepthChartDiscoveryResponse> Seasons,
    IReadOnlyList<DepthChartSourceResponse> Sources, string Provider = "basketball_reference");
/// <summary>List/polling payload: source evidence is loaded only through the full run detail.</summary>
public sealed record DepthChartRunSummaryResponse(long RunId, string JobType, string Status, string ParserVersion,
    bool ForceRefresh, long? ParentRunId, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    string? ErrorText, DepthChartProgress Progress, IReadOnlyList<DepthChartDiscoveryResponse> Seasons,
    string Provider = "basketball_reference");
public sealed record DepthChartRunTeamResponse(DepthChartTeamResponse Team, DepthChartAttemptResponse Attempt,
    string? SourceUrl);

public interface IDepthChartService
{
    Task<long> StartAsync(StartDepthChartRequest request, CancellationToken cancellationToken = default);
    Task<long> CreateRetryAsync(long runId, RetryDepthChartRequest request, CancellationToken cancellationToken = default);
    Task ExecuteAsync(long runId, Action<DepthChartProgress>? report = null, CancellationToken cancellationToken = default);
    Task CompleteAsync(long runId, string? errorText = null, bool interrupted = false, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DepthChartCoverageResponse>> GetCoverageAsync(CancellationToken cancellationToken = default);
    Task<DepthChartPage<DepthChartTeamResponse>> GetTeamsAsync(short? seasonEndYear, string? team,
        string? state, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<DepthChartDetailResponse?> GetChartAsync(long teamSeasonId, long? versionId = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DepthChartVersionResponse>?> GetVersionsAsync(long teamSeasonId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<DepthChartRunResponse>> GetRunsAsync(int limit, CancellationToken cancellationToken = default);
    Task<DepthChartPage<DepthChartRunSummaryResponse>> GetRunSummariesAsync(int page, int pageSize, CancellationToken cancellationToken = default);
    Task<DepthChartRunSummaryResponse?> GetRunStatusAsync(long runId, CancellationToken cancellationToken = default);
    Task<DepthChartRunResponse?> GetRunAsync(long runId, CancellationToken cancellationToken = default);
    Task<DepthChartPage<DepthChartRunTeamResponse>?> GetRunTeamsAsync(long runId, string group,
        int page, int pageSize, CancellationToken cancellationToken = default);
}

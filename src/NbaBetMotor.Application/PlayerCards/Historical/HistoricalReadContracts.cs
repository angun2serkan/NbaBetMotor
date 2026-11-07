namespace NbaBetMotor.Application.PlayerCards.Historical;

public sealed record HistoricalReadPage<T>(int Page, int PageSize, long Total, IReadOnlyList<T> Items);
public sealed record HistoricalSeasonReadOption(int SeasonEndYear, string Label, bool IsPastSeason,
    int ReferencePublicationCount, int ReadySourceCount, int DatasetCount);
public sealed record HistoricalReferenceReadOption(long PublicationId, int SeasonEndYear, int PlayerCount,
    string ManifestHash, string ProfileVersion, DateTimeOffset? PublishedAt);
public sealed record HistoricalReadOptions(int CurrentSeasonEndYear, int? SelectedSeasonEndYear,
    IReadOnlyList<HistoricalSeasonReadOption> Seasons, HistoricalReadPage<HistoricalReferenceReadOption>? References);

public sealed record HistoricalDatasetListRequest(int? SeasonEndYear = null, string? Status = null,
    int Page = 1, int PageSize = 25);
public sealed record HistoricalJobListRequest(int? SeasonEndYear = null, long? DatasetId = null,
    string? Status = null, int Page = 1, int PageSize = 25);

/// <summary>Operational provenance/progress; full-season counts are not model features.</summary>
public sealed record HistoricalDatasetReadInfo(long DatasetId, int SeasonEndYear, DateOnly FromDate, DateOnly ToDate,
    long SourceId, long SnapshotId, string SourceHash, long ReferencePublicationId, string ReferenceManifestHash,
    long ProfileId, string ProfileHash, string ProfileVersion, string CalculatorVersion, string NumericContractVersion,
    string ContractVersion, string DatasetHash, string Status, int ExpectedDayCount, long ExpectedPlayerDayCount,
    int ReadyDayCount, long ReadyPlayerDayCount, DateTimeOffset CreatedAt, DateTimeOffset? PublishedAt,
    string? ManifestHash, long? PublicationJobId, Guid? CleanupJobId = null);

public sealed record HistoricalJobReadInfo(long JobId, int SeasonEndYear, long? DatasetId, long? SourceId,
    long ReferencePublicationId, long ProfileId, DateOnly FromDate, DateOnly ToDate, string IdempotencyKey,
    string Status, long? ParentJobId, DateTimeOffset CreatedAt, DateTimeOffset? StartedAt, DateTimeOffset? CompletedAt,
    DateOnly? LastCompletedDate, string? ErrorCode, string? Message, string? DatasetStatus,
    string? DatasetHash, string? ManifestHash, int? ExpectedDayCount, long? ExpectedPlayerDayCount,
    int? ReadyDayCount, long? ReadyPlayerDayCount, string SourceSelectionMode = "frozen", string? ExpectedSourceHash = null,
    Guid? CleanupJobId = null);

/// <summary>Frozen calendar dates exist before day rows; pending days have no materialized expected-player count.</summary>
public sealed record HistoricalDatasetDayReadInfo(long DatasetId, DateOnly AsOfDateExclusive, int GameCount,
    int ExcludedGameCount, string Status, int? ExpectedPlayerCount, int StoredPlayerCount,
    DateTimeOffset? ReadyAt, string? ErrorCode, string? Message);
public sealed record HistoricalDatasetDaysReadPage(long DatasetId, string DatasetHash, string? ManifestHash,
    HistoricalReadPage<HistoricalDatasetDayReadInfo> Days);

/// <summary>PlayerName is a current display label; IDs and frozen hashes identify the historical state.</summary>
public sealed record HistoricalPlayerDayReadRow(long PlayerDayId, long PlayerId, string PlayerName,
    long? AnnualCardId, string Status, string CoverageStatus, int IncludedPlayerGames, int? ExcludedPlayerGames,
    int? DaysSinceLastObservation, int? DaysSinceLastParticipation, string InputHash, string ResultHash,
    DateTimeOffset CalculatedAt);
public sealed record HistoricalDayPlayersReadPage(long DatasetId, string DatasetHash, string? ManifestHash,
    HistoricalDatasetDayReadInfo Day, HistoricalReadPage<HistoricalPlayerDayReadRow> Players);
public sealed record HistoricalPlayerDayReadDetail(string ReadContractVersion, HistoricalModelDataset Dataset,
    HistoricalModelPlayerDay Value);

/// <summary>Only browsing; no production, recovery, profile creation, capture or latest-version substitution.</summary>
public interface IHistoricalReadQueryService
{
    Task<HistoricalReadOptions> GetOptionsAsync(int? seasonEndYear = null, int page = 1, int pageSize = 25,
        CancellationToken token = default);
    Task<HistoricalReadPage<HistoricalDatasetReadInfo>> GetDatasetsAsync(HistoricalDatasetListRequest request,
        CancellationToken token = default);
    Task<HistoricalDatasetReadInfo> GetDatasetAsync(long datasetId, CancellationToken token = default);
    Task<HistoricalReadPage<HistoricalJobReadInfo>> GetJobsAsync(HistoricalJobListRequest request,
        CancellationToken token = default);
    Task<HistoricalJobReadInfo> GetJobAsync(long jobId, CancellationToken token = default);
    Task<HistoricalDatasetDaysReadPage> GetDaysAsync(long datasetId, int page = 1, int pageSize = 25,
        CancellationToken token = default);
    Task<HistoricalDatasetDayReadInfo> GetDayAsync(long datasetId, DateOnly asOfDateExclusive,
        CancellationToken token = default);
    Task<HistoricalDayPlayersReadPage> GetPlayersAsync(long datasetId, DateOnly asOfDateExclusive,
        long? playerId = null, int page = 1, int pageSize = 25, CancellationToken token = default);
}

public sealed class HistoricalReadConflictException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}

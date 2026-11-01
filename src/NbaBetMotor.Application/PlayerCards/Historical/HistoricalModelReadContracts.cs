namespace NbaBetMotor.Application.PlayerCards.Historical;

public static class HistoricalModelReadContract
{
    public const string Version = "historical-model-read-v1";
    public const int DefaultBatchSize = 100;
    public const int MaxBatchSize = 250;
    public const int MaxPlayerIds = 500;
}

/// <summary>Dates select stored day cutoffs inclusively; their observations already satisfy GameDate &lt; cutoff.</summary>
public sealed record HistoricalModelReadRequest(long DatasetId, DateOnly FromDate, DateOnly ToDate,
    IReadOnlyList<long>? PlayerIds = null, int BatchSize = HistoricalModelReadContract.DefaultBatchSize,
    HistoricalModelReadCursor? After = null, string? ExpectedManifestHash = null);

/// <summary>Continuation belongs to one immutable publication and normalized filter, not a mutable latest head.</summary>
public sealed record HistoricalModelReadCursor(string ReadContractVersion, long DatasetId, string ManifestHash,
    string SelectionHash, DateOnly AsOfDateExclusive, long PlayerId);

/// <summary>Provenance for reproducible reads, not target-game features or labels.</summary>
public sealed record HistoricalModelDataset(long DatasetId, string DatasetHash, string ManifestHash,
    DateTimeOffset PublishedAt, long PublicationJobId, int SeasonEndYear, DateOnly FromDate, DateOnly ToDate,
    int ExpectedDayCount, long ExpectedPlayerDayCount, string ContractVersion,
    long SourceId, long SnapshotId, string SourceHash, long ReferencePublicationId, string ReferenceManifestHash,
    long ProfileId, string ProfileHash, string ProfileVersion, string CalculatorVersion, string NumericContractVersion);

/// <summary>WindowSize zero means season-to-date; season-wide game ID lists are deliberately not materialized.</summary>
public sealed record HistoricalModelWindow(int WindowSize, int? HalfLife, int GamesObserved, int GamesPlayed,
    int GamesParticipationKnown, DateOnly? FirstObservedDate, DateOnly? LatestObservedDate, DateOnly? LatestPlayedDate,
    IReadOnlyList<long>? PlayedGameIds, IReadOnlyList<long>? RosterGameIds,
    CardRatioSummary Participation, CardRatioSummary StarterFrequency, CardRatioSummary H2TimeShare,
    IReadOnlyDictionary<CardScope, CardScopeSummary> Halves);

/// <summary>Stored historical state and provenance; the target game's first half and second-half labels are absent.</summary>
public sealed record HistoricalModelPlayerDay(long PlayerDayId, long DatasetId, long PlayerId,
    DateOnly AsOfDateExclusive, long? AnnualCardId, string ReferenceStatus, int? ReferenceSeasonEndYear,
    string Status, int IncludedPlayerGames, int? ExcludedPlayerGames, string CoverageStatus,
    int? DaysSinceLastObservation, int? DaysSinceLastParticipation, string InputHash, string ResultHash,
    DateTimeOffset CalculatedAt, IReadOnlyDictionary<int, HistoricalModelWindow> Windows,
    IReadOnlyList<CardTeamStint> TeamStints, IReadOnlyList<CardIssue> Issues);

public sealed record HistoricalModelBatch(string ReadContractVersion, HistoricalModelDataset Dataset,
    DateOnly FromDate, DateOnly ToDate, IReadOnlyList<HistoricalModelPlayerDay> Items,
    HistoricalModelReadCursor? NextCursor);

/// <summary>Reads bounded typed batches from one published dataset without calculation, production or current-data fallback.</summary>
public interface IHistoricalModelReader
{
    Task<HistoricalModelBatch> ReadAsync(HistoricalModelReadRequest request, CancellationToken cancellationToken = default);
}

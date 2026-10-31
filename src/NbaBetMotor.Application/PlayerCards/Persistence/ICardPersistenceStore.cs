namespace NbaBetMotor.Application.PlayerCards.Persistence;

public sealed record CardProfileInfo(long ProfileId, string Kind, string Version, string ProfileHash);
public sealed record StoredCardSnapshot(long SnapshotId, string InputHash, CardInputCapture Capture);
public sealed record StoredSeasonCard(long CardId, long SnapshotId, long ProfileId, string InputHash,
    string ResultHash, DateTimeOffset CalculatedAt, SeasonCardResult Value);
public sealed record StoredDailyState(long StateId, long SnapshotId, long ProfileId, long? AnnualCardId,
    string AnnualDependencyHash, string InputHash, string ResultHash, DateTimeOffset CalculatedAt, DailyStateResult Value);
public sealed record CardRunRequest(string Kind, int SeasonEndYear, DateOnly? AsOfDateExclusive,
    long SnapshotId, IReadOnlyList<long> PlayerIds, string IdempotencyKey, string LogicalJobKey,
    string PublicationScope = "full", long? ReferencePublicationId = null, long? ParentRunId = null,
    long? OwningDailyJobId = null, long? OwningAnnualJobId = null);
public sealed record CardRunItemInfo(long PlayerId, string Status, long? AnnualCardId, long? DailyStateId, string? ErrorCode);
public sealed record CardRunInfo(long RunId, string Status, string ReadinessStatus, long SnapshotId,
    IReadOnlyList<long> ExpectedPlayerIds, IReadOnlyList<CardRunItemInfo> Items);
public sealed record CardPublicationEntry(long PlayerId, long? AnnualCardId = null, long? DailyStateId = null);
public sealed record CardPublicationRequest(long SnapshotId, IReadOnlyList<CardPublicationEntry> Items,
    string PublicationScope = "full", long? ReferencePublicationId = null,
    long? ExpectedHeadPublicationId = null, bool AdvanceCurrentHead = true, long? OwningDailyJobId = null,
    long? OwningDailyRunId = null, long? OwningAnnualJobId = null, long? OwningAnnualRunId = null);
public sealed record CardPublicationInfo(long PublicationId, string Kind, short SeasonEndYear,
    DateOnly? AsOfDateExclusive, long ProfileId, long SnapshotId, string PublicationScope,
    string ManifestHash, long? ReferencePublicationId, IReadOnlyList<CardPublicationEntry> Items);

/// <summary>Durable, versioned storage operations; scheduling and HTTP are separate application stages.</summary>
public interface ICardPersistenceStore
{
    Task<CardProfileInfo> EnsureProfileAsync(string kind, CancellationToken cancellationToken = default);
    /// <summary>Creates or reuses a profile in the caller's transaction without committing it.</summary>
    Task<CardProfileInfo> EnsureProfileInCurrentTransactionAsync(string kind,
        CancellationToken cancellationToken = default) => throw new NotSupportedException("Transactional profiles are not supported by this implementation.");
    Task<StoredCardSnapshot> CaptureAsync(CardInputReadRequest request, CancellationToken cancellationToken = default);
    /// <summary>Captures inside an existing repeatable-read/serializable transaction without committing it.</summary>
    Task<StoredCardSnapshot> CaptureInCurrentTransactionAsync(CardInputReadRequest request,
        CancellationToken cancellationToken = default) => throw new NotSupportedException("Transactional capture is not supported by this implementation.");
    Task<StoredCardSnapshot> LoadSnapshotAsync(long snapshotId, CancellationToken cancellationToken = default);
    Task<StoredSeasonCard> CalculateSeasonAsync(long snapshotId, long playerId, CancellationToken cancellationToken = default);
    Task<StoredDailyState> CalculateDailyAsync(long snapshotId, long playerId, long? annualCardId = null,
        CancellationToken cancellationToken = default);
    Task<StoredSeasonCard> GetSeasonAsync(long cardId, CancellationToken cancellationToken = default);
    Task<StoredDailyState> GetDailyAsync(long stateId, CancellationToken cancellationToken = default);
    Task<CardRunInfo> CreateRunAsync(CardRunRequest request, CancellationToken cancellationToken = default);
    Task<CardRunInfo> GetRunAsync(long runId, CancellationToken cancellationToken = default);
    Task SaveRunItemAsync(long runId, long playerId, string status, long? annualCardId = null,
        long? dailyStateId = null, string? errorCode = null, CancellationToken cancellationToken = default);
    Task<CardRunInfo> CompleteRunAsync(long runId, CancellationToken cancellationToken = default);
    Task<CardPublicationInfo> PublishAsync(CardPublicationRequest request, CancellationToken cancellationToken = default);
    Task<CardPublicationInfo> GetPublicationAsync(long publicationId, CancellationToken cancellationToken = default);
    Task<CardPublicationInfo?> GetHeadAsync(string kind, int seasonEndYear, DateOnly? asOfDateExclusive = null,
        bool current = false, string publicationScope = "full", CancellationToken cancellationToken = default);
}

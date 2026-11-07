namespace NbaBetMotor.Domain.Entities.PlayerCards;

/// <summary>Sealed shared raw-season input; it does not depend on a target-season result card.</summary>
public sealed class HistoricalCardSourceRecord
{
    public long SourceId { get; set; }
    public short SeasonEndYear { get; set; }
    public long SnapshotId { get; set; }
    public required string SourceHash { get; set; }
    public string ExclusionPolicy { get; set; } = "retain_review_rosters_v1";
    public string Status { get; set; } = "capturing";
    public int GameCount { get; set; }
    public long ObservationCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? SealedAt { get; set; }
}

/// <summary>Frozen catalogue membership; fully excluded review games carry no usable roster identities.</summary>
public sealed class HistoricalCardSourceGameRecord
{
    public long SourceId { get; set; }
    public long GameId { get; set; }
    public DateOnly GameDate { get; set; }
    public bool IsExcluded { get; set; }
    public long[] RosterPlayerIds { get; set; } = [];
    public required string RowHash { get; set; }
}

/// <summary>A versioned historical season dataset and its eventual immutable publication manifest.</summary>
public sealed class HistoricalPlayerDatasetRecord
{
    public long DatasetId { get; set; }
    public long SourceId { get; set; }
    public long ReferencePublicationId { get; set; }
    public long ProfileId { get; set; }
    public short SeasonEndYear { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public string ContractVersion { get; set; } = "historical-player-day-v1";
    public required string DatasetHash { get; set; }
    public string Status { get; set; } = "building";
    public Guid? CleanupJobId { get; set; }
    public int ExpectedDayCount { get; set; }
    public long ExpectedPlayerDayCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }
    public string? ManifestHash { get; set; }
}

/// <summary>A day checkpoint; ready means its complete expected player set is immutable.</summary>
public sealed class HistoricalDatasetDayRecord
{
    public long DatasetId { get; set; }
    public DateOnly AsOfDateExclusive { get; set; }
    public string Status { get; set; } = "pending";
    public int ExpectedPlayerCount { get; set; }
    public DateTimeOffset? ReadyAt { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
}

/// <summary>Player identity, quality and provenance for a frozen day; numbers live in typed window rows.</summary>
public sealed class HistoricalPlayerDayRecord
{
    public long PlayerDayId { get; set; }
    public long DatasetId { get; set; }
    public DateOnly AsOfDateExclusive { get; set; }
    public long PlayerId { get; set; }
    public long? AnnualCardId { get; set; }
    public string Status { get; set; } = "ready";
    public int IncludedPlayerGames { get; set; }
    public int ExcludedPlayerGames { get; set; }
    public string CoverageStatus { get; set; } = "complete";
    public int? DaysSinceLastObservation { get; set; }
    public int? DaysSinceLastParticipation { get; set; }
    public required string InputHash { get; set; }
    public required string ResultHash { get; set; }
    public string IssuesJson { get; set; } = "[]";
    public string TeamStintsJson { get; set; } = "[]";
    public DateTimeOffset CalculatedAt { get; set; }
}

/// <summary>Durable preparation request skeleton; this type does not schedule or start production.</summary>
public sealed class HistoricalDatasetJobRecord
{
    public long JobId { get; set; }
    public short SeasonEndYear { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public long ReferencePublicationId { get; set; }
    public long ProfileId { get; set; }
    public long? SourceId { get; set; }
    public long? DatasetId { get; set; }
    public string SourceSelectionMode { get; set; } = "frozen";
    public string? ExpectedSourceHash { get; set; }
    public required string IdempotencyKey { get; set; }
    public long? ParentJobId { get; set; }
    public string Status { get; set; } = "queued";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateOnly? LastCompletedDate { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
}

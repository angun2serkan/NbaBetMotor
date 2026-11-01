namespace NbaBetMotor.Application.PlayerCards.Historical;

public sealed record HistoricalSourceSelection(int SeasonEndYear, long ReferencePublicationId,
    DateOnly? FromDate = null, DateOnly? ToDate = null);

public sealed record HistoricalSourceScope(int SeasonEndYear, long ReferencePublicationId,
    DateOnly FromDate, DateOnly ToDate);

public sealed record HistoricalSourceDayPreview(DateOnly AsOfDateExclusive, int GameCount,
    int ExcludedGameCount, int PlayerCount);

public sealed record HistoricalSourceCoverage(int SeasonGameCount, int IncludedSeasonGameCount,
    int ExcludedSeasonGameCount, long ObservationCount, int SeasonRosterPlayerCount,
    int MatchDayCount, long ExpectedPlayerDayCount, IReadOnlyList<HistoricalSourceDayPreview> Days);

/// <summary>Ready means the shared raw source can be frozen, not that player-day results exist.</summary>
public sealed record HistoricalSourcePreview(HistoricalSourceScope Scope, string Status, bool CanCapture,
    HistoricalSourceCoverage? Coverage, long? ExistingSourceId, long? ExistingSnapshotId, string? InputHash,
    string? ErrorCode, string Message, IReadOnlyList<string> Warnings);

public sealed record HistoricalSourceGame(long GameId, DateOnly GameDate, bool IsExcluded,
    IReadOnlyList<long> RosterPlayerIds, string RowHash);

/// <summary>A sealed raw source is independent of a model profile or a previous annual publication.</summary>
public sealed record StoredHistoricalCardSource(long SourceId, int SeasonEndYear, long SnapshotId,
    string SourceHash, long ObservationCount, DateTimeOffset CreatedAt, DateTimeOffset SealedAt,
    IReadOnlyList<HistoricalSourceGame> Games, string ExclusionPolicy = HistoricalExclusionPolicy.Legacy);

public sealed record HistoricalSourceCaptureResult(StoredHistoricalCardSource Source, bool Reused);

public interface IHistoricalCardSourceService
{
    Task<HistoricalSourcePreview> PreviewAsync(HistoricalSourceSelection selection, CancellationToken token = default);
    Task<HistoricalSourceCaptureResult> CaptureAsync(int seasonEndYear, CancellationToken token = default);
    /// <summary>Reuses or captures only the exact preview hash; a changed current source must not replace it.</summary>
    Task<HistoricalSourceCaptureResult> CaptureExpectedAsync(int seasonEndYear, string expectedSourceHash,
        CancellationToken token = default) => throw new NotSupportedException("Expected historical source capture is not supported.");
    Task<StoredHistoricalCardSource> GetAsync(long sourceId, CancellationToken token = default);
}

public sealed class HistoricalSourceNotReadyException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}

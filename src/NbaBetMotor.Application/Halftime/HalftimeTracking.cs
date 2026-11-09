namespace NbaBetMotor.Application.Halftime;

public enum NbaLiveState { Scheduled, FirstQuarter, SecondQuarter, Halftime, SecondHalfOrFinal, PostponedOrCancelled }

public sealed record HalftimeStats(
    int? SecondsPlayed = null, int? Pts = null, int? Reb = null, int? Ast = null,
    int? Tov = null, int? Pf = null, int? Fgm = null, int? Fga = null, int? Fg3m = null,
    int? Fg3a = null, int? Ftm = null, int? Fta = null, int? Orb = null, int? Drb = null,
    int? Stl = null, int? Blk = null, int? PlusMinus = null);

public sealed record HalftimePlayer(
    string Id, string Name, string? Position, bool? Starter, bool? Played, string? Comment, HalftimeStats? Stats);

public sealed record HalftimeTeam(string Id, string Name, HalftimeStats? Stats, IReadOnlyList<HalftimePlayer> Players);

public sealed record HalftimeBoxScore(HalftimeTeam Home, HalftimeTeam Away);

public sealed record NbaLiveGame(
    string NbaGameId, string HomeTeam, string AwayTeam, NbaLiveState State, int? SecondsRemaining,
    short? HomeScore, short? AwayScore, HalftimeBoxScore? Statistics, string SourceUrl,
    bool HasCompleteStatistics = false, string? StatisticsIssue = null);

public interface INbaHalftimeLiveSource
{
    Task<NbaLiveGame> ReadAsync(string nbaGameId, CancellationToken cancellationToken);
}

public sealed class NbaLiveSourceException(string stage, string message) : Exception(message)
{
    public string Stage { get; } = stage;
}

public sealed record HalftimeCapture(
    DateTimeOffset ConfirmedAtUtc, DateTimeOffset ObservedAtUtc, short? HomeScore, short? AwayScore,
    HalftimeBoxScore? Statistics, string SourceUrl);

public sealed record HalftimeTrackingCandidate(
    string NbaGameId, string HomeTeam, string AwayTeam, DateTimeOffset ScheduledStartAtUtc,
    long? Revision, int AttemptCount, DateTimeOffset? ConfirmedAtUtc, HalftimeCapture? PendingCapture,
    string? Status = null, DateTimeOffset? LastConfirmedHalftimeAtUtc = null, DateTimeOffset? FirstSecondHalfAtUtc = null);

public sealed record HalftimeTrackingAttempt(
    string Status, string Stage, string Level, string Message, DateTimeOffset CheckedAtUtc,
    DateTimeOffset? NextCheckAtUtc, DateTimeOffset? ConfirmedAtUtc,
    HalftimeCapture? PendingCapture = null, HalftimeCapture? Capture = null,
    DateTimeOffset? LastConfirmedHalftimeAtUtc = null, DateTimeOffset? FirstSecondHalfAtUtc = null);

public sealed record HalftimeTrackingSummary(string Status, DateTimeOffset? LastCheckedAtUtc);

public sealed record HalftimeDiagnostic(DateTimeOffset OccurredAtUtc, string Stage, string Level, string Message);

public sealed record HalftimeObservationDetail(
    DateTimeOffset? ConfirmedAtUtc, DateTimeOffset ObservedAtUtc, DateTimeOffset RecordedAtUtc,
    short? HomeScore, short? AwayScore, HalftimeBoxScore? Statistics, string? SourceUrl);

public sealed record HalftimeTrackingDetail(
    string Status, DateTimeOffset? LastCheckedAtUtc, int AttemptCount, DateTimeOffset? NextCheckAtUtc,
    HalftimeObservationDetail? Observation, IReadOnlyList<HalftimeDiagnostic> Diagnostics);

public interface IHalftimeTrackingStore
{
    Task<IReadOnlyList<HalftimeTrackingCandidate>> GetDueAsync(
        DateTimeOffset now, TimeSpan startDelay, TimeSpan trackingWindow, int limit, CancellationToken ct);

    Task<bool> RecordAsync(HalftimeTrackingCandidate candidate, HalftimeTrackingAttempt attempt, CancellationToken ct);

    Task<HalftimeTrackingDetail?> GetDetailAsync(string nbaGameId, CancellationToken ct);

    Task<IReadOnlyDictionary<string, HalftimeTrackingSummary>> GetSummariesAsync(IReadOnlyList<string> ids, CancellationToken ct);
}

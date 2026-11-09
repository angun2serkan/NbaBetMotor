using System.Text.Json.Serialization;

namespace NbaBetMotor.Application.Halftime;

public sealed record HalftimeGameResponse(
    string NbaGameId, string HomeTeam, string AwayTeam, DateTimeOffset ScheduledStartAtUtc,
    short? HalftimeHomeScore, short? HalftimeAwayScore, int OddsObservationCount, bool HasNbaObservation = false,
    string? NbaTrackingStatus = null, DateTimeOffset? NbaLastCheckedAtUtc = null, int BilyonerBrowserCaptureCount = 0);

public sealed record RegisterHalftimeGameRequest(string? HomeTeam, string? AwayTeam, DateTimeOffset? ScheduledStartAtUtc);
public sealed record UpdateHalftimeGameRequest(
    string? NbaGameId, string? HomeTeam, string? AwayTeam, DateTimeOffset? ScheduledStartAtUtc);

public sealed record TotalOddsLine([property: JsonRequired] decimal Line, decimal? UnderOdds, decimal? OverOdds);

public sealed record HandicapOddsLine([property: JsonRequired] decimal Line, string Side, decimal? Hms1Odds, decimal? Hms2Odds);

public sealed record SaveHalftimeOddsRequest(
    Guid SubmissionId, DateTimeOffset? ObservedAtUtc, bool? Team1IsHome,
    IReadOnlyList<TotalOddsLine?>? Totals, IReadOnlyList<HandicapOddsLine?>? Handicaps);

public sealed record HalftimeOddsResponse(
    Guid SubmissionId, DateTimeOffset ObservedAtUtc, DateTimeOffset RecordedAtUtc, bool? Team1IsHome,
    IReadOnlyList<TotalOddsLine> Totals, IReadOnlyList<HandicapOddsLine> Handicaps)
{
    public string Source => "bilyoner_manual";
}

public sealed record HalftimeOddsSubmission(
    Guid SubmissionId, DateTimeOffset ObservedAtUtc, bool? Team1IsHome,
    IReadOnlyList<TotalOddsLine> Totals, IReadOnlyList<HandicapOddsLine> Handicaps);

public enum HalftimeGameChangeStatus { Changed, UnknownGame, LiveObservation, IdentityConflict, OddsCountChanged, AfterObservedOdds }
public enum HalftimeOddsSaveStatus { Saved, UnknownGame, BeforeTipoff, SubmissionConflict, UnknownObservation, StaleObservation }

public interface IHalftimeOddsService
{
    Task<IReadOnlyList<HalftimeGameResponse>> GetGamesAsync(DateTimeOffset from, DateTimeOffset until, CancellationToken ct);
    Task<HalftimeGameResponse?> RegisterGameAsync(
        string nbaGameId, string homeTeam, string awayTeam, DateTimeOffset scheduledStartAtUtc, CancellationToken ct);
    Task<(HalftimeGameChangeStatus Status, HalftimeGameResponse? Game)> UpdateGameAsync(
        string originalNbaGameId, string nbaGameId, string homeTeam, string awayTeam, DateTimeOffset scheduledStartAtUtc, CancellationToken ct);
    Task<HalftimeGameChangeStatus> DeleteGameAsync(string nbaGameId, int expectedOddsObservationCount, CancellationToken ct);
    Task<IReadOnlyList<HalftimeOddsResponse>?> GetOddsAsync(string nbaGameId, CancellationToken ct);
    Task<(HalftimeOddsSaveStatus Status, HalftimeOddsResponse? Observation)> SaveOddsAsync(
        string nbaGameId, HalftimeOddsSubmission submission, CancellationToken ct);
    Task<(HalftimeOddsSaveStatus Status, HalftimeOddsResponse? Observation)> UpdateOddsAsync(
        string nbaGameId, HalftimeOddsSubmission submission, DateTimeOffset expectedRecordedAtUtc, CancellationToken ct);
    Task<HalftimeOddsSaveStatus> DeleteOddsAsync(
        string nbaGameId, Guid submissionId, DateTimeOffset expectedRecordedAtUtc, CancellationToken ct);
}

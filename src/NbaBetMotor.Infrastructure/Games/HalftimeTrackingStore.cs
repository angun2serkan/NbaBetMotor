using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NbaBetMotor.Application.Halftime;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Games;

internal sealed class HalftimeTrackingStore(NbaDbContext db, TimeProvider clock, IConfiguration configuration) : IHalftimeTrackingStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] ActiveStatuses = ["waiting", "watching", "source-error"];
    private readonly string[] pilotGameIds = BilyonerBrowserPilot.GetGameIds(configuration["BilyonerPilot:GameIds"]).ToArray();
    private readonly bool managedBilyoner = bool.TryParse(configuration["Bilyoner:Managed"], out var managed) && managed;

    public async Task<IReadOnlyList<HalftimeTrackingCandidate>> GetDueAsync(
        DateTimeOffset now, TimeSpan startDelay, TimeSpan trackingWindow, int limit, CancellationToken ct)
    {
        var startThreshold = now - startDelay;
        var expiryThreshold = now - trackingWindow;
        var candidates = await (
            from fixture in FixturesWithTracking()
            let game = fixture.Game
            let state = fixture.State
            let hasObservation = db.HalftimeObservations.Any(row => row.NbaGameId == game.NbaGameId)
            where game.ScheduledStartAtUtc <= startThreshold
                && (!hasObservation && (state == null || ActiveStatuses.Contains(state.Status))
                    || hasObservation && state != null && state.Status == "captured" && (managedBilyoner || pilotGameIds.Contains(game.NbaGameId))
                    && state.NextAttemptAtUtc != null && state.FirstSecondHalfAtUtc == null)
                && (state == null || game.ScheduledStartAtUtc <= expiryThreshold
                    || state.NextAttemptAtUtc == null || state.NextAttemptAtUtc <= now)
            orderby game.ScheduledStartAtUtc <= expiryThreshold,
                state == null ? game.ScheduledStartAtUtc : state.NextAttemptAtUtc ?? game.ScheduledStartAtUtc,
                game.ScheduledStartAtUtc, game.NbaGameId
            select new
            {
                game.NbaGameId, game.HomeTeam, game.AwayTeam, game.ScheduledStartAtUtc,
                Revision = state == null ? (long?)null : state.Revision,
                AttemptCount = state == null ? 0 : state.AttemptCount,
                ConfirmedAt = state == null ? null : state.HalftimeConfirmedAtUtc,
                PendingCapture = state == null ? null : state.PendingCaptureJson,
                Status = state == null ? null : state.Status,
                LastConfirmedAt = state == null ? null : state.LastConfirmedHalftimeAtUtc,
                FirstSecondHalfAt = state == null ? null : state.FirstSecondHalfAtUtc
            }).Take(limit).ToArrayAsync(ct);

        return candidates.Select(row => new HalftimeTrackingCandidate(
            row.NbaGameId, row.HomeTeam, row.AwayTeam, row.ScheduledStartAtUtc, row.Revision, row.AttemptCount,
            row.ConfirmedAt, ReadJson<HalftimeCapture>(row.PendingCapture), row.Status, row.LastConfirmedAt, row.FirstSecondHalfAt)).ToArray();
    }

    public async Task<bool> RecordAsync(HalftimeTrackingCandidate candidate, HalftimeTrackingAttempt attempt, CancellationToken ct)
    {
        await using var transaction = await HalftimeGameWriteLock.AcquireAsync(db, ct, candidate.NbaGameId);
        var game = await db.HalftimeGames.AsNoTracking().SingleOrDefaultAsync(row => row.NbaGameId == candidate.NbaGameId, ct);
        if (game is null || game.HomeTeam != candidate.HomeTeam || game.AwayTeam != candidate.AwayTeam
            || game.ScheduledStartAtUtc != candidate.ScheduledStartAtUtc)
            return false;
        var state = await db.HalftimeTrackingStates.AsTracking().SingleOrDefaultAsync(row => row.NbaGameId == candidate.NbaGameId, ct);
        var prior = state is not null && MatchesFixture(state, game) ? state : null;
        var hasObservation = await db.HalftimeObservations.AnyAsync(row => row.NbaGameId == candidate.NbaGameId, ct);
        var phaseOnly = hasObservation && prior is { Status: "captured", NextAttemptAtUtc: not null, FirstSecondHalfAtUtc: null }
            && (managedBilyoner || pilotGameIds.Contains(candidate.NbaGameId)) && attempt.Status == "captured" && attempt.Capture is null;
        if (prior?.Revision != candidate.Revision || !phaseOnly && (hasObservation || prior is not null && !ActiveStatuses.Contains(prior.Status)))
            return false;

        var checkedAt = attempt.CheckedAtUtc.ToUniversalTime();
        if (prior is not null && checkedAt < prior.LastCheckedAtUtc)
            return false;

        var revision = (state?.Revision ?? 0) + 1;
        var firstRevision = prior?.FirstRevision ?? revision;
        var attemptCount = (prior?.AttemptCount ?? 0) + 1;
        var retrying = attempt.NextCheckAtUtc is not null
            && (attempt.Status == "source-error" || attempt.Level == "error" || attempt.PendingCapture is not null);
        var retryCount = (prior?.RetryCount ?? 0) + (retrying ? 1 : 0);
        var stage = BoundedText(attempt.Stage, 48);
        var level = BoundedText(attempt.Level, 16);
        var message = BoundedText(attempt.Message, 500);
        var appendDiagnostic = prior is null || prior.Status != attempt.Status || prior.Stage != stage
            || prior.Level != level || prior.Message != message || retrying;

        var pendingCapture = attempt.PendingCapture is { } pending
            ? JsonSerializer.Serialize(pending with { SourceUrl = SafeSourceUrl(pending.SourceUrl) ?? string.Empty }, JsonOptions)
            : prior?.PendingCaptureJson;
        if (attempt.Capture is { } capture)
        {
            var observedAt = capture.ObservedAtUtc.ToUniversalTime();
            var recordedAt = clock.GetUtcNow();
            db.HalftimeObservations.Add(new HalftimeObservation
            {
                NbaGameId = candidate.NbaGameId,
                ConfirmedAtUtc = capture.ConfirmedAtUtc.ToUniversalTime(),
                ObservedAtUtc = observedAt,
                RecordedAtUtc = recordedAt < observedAt ? observedAt : recordedAt,
                HomeScore = capture.HomeScore,
                AwayScore = capture.AwayScore,
                StatisticsJson = capture.Statistics is null ? null : JsonSerializer.Serialize(capture.Statistics, JsonOptions),
                SourceUrl = SafeSourceUrl(capture.SourceUrl)
            });
        }

        if (state is null)
        {
            state = new HalftimeTrackingState
            {
                NbaGameId = game.NbaGameId, FixtureHomeTeam = game.HomeTeam, FixtureAwayTeam = game.AwayTeam,
                Status = attempt.Status, Stage = stage, Level = level, Message = message
            };
            db.HalftimeTrackingStates.Add(state);
        }

        state.FixtureHomeTeam = game.HomeTeam;
        state.FixtureAwayTeam = game.AwayTeam;
        state.FixtureScheduledStartAtUtc = game.ScheduledStartAtUtc;
        state.Revision = revision;
        state.FirstRevision = firstRevision;
        state.Status = attempt.Status;
        state.Stage = stage;
        state.Level = level;
        state.Message = message;
        state.LastCheckedAtUtc = checkedAt;
        state.NextAttemptAtUtc = attempt.NextCheckAtUtc?.ToUniversalTime();
        state.HalftimeConfirmedAtUtc = attempt.ConfirmedAtUtc?.ToUniversalTime() ?? prior?.HalftimeConfirmedAtUtc;
        state.LastConfirmedHalftimeAtUtc = attempt.LastConfirmedHalftimeAtUtc?.ToUniversalTime() ?? prior?.LastConfirmedHalftimeAtUtc;
        state.FirstSecondHalfAtUtc = prior?.FirstSecondHalfAtUtc ?? attempt.FirstSecondHalfAtUtc?.ToUniversalTime();
        state.AttemptCount = attemptCount;
        state.RetryCount = retryCount;
        state.PendingCaptureJson = attempt.Capture is null && ActiveStatuses.Contains(attempt.Status) ? pendingCapture : null;

        if (appendDiagnostic)
        {
            db.HalftimeTrackingEvents.Add(new HalftimeTrackingEvent
            {
                NbaGameId = game.NbaGameId, Revision = revision, Status = attempt.Status, Stage = stage,
                Level = level, Message = message, OccurredAtUtc = checkedAt, AttemptCount = attemptCount, RetryCount = retryCount
            });
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return true;
    }

    public async Task<HalftimeTrackingDetail?> GetDetailAsync(string nbaGameId, CancellationToken ct)
    {
        var match = await (
            from fixture in FixturesWithTracking()
            where fixture.Game.NbaGameId == nbaGameId
            join observation in db.HalftimeObservations.AsNoTracking() on fixture.Game.NbaGameId equals observation.NbaGameId into observations
            from observation in observations.DefaultIfEmpty()
            select new { fixture.State, Observation = observation }).SingleOrDefaultAsync(ct);
        if (match is null)
            return null;

        var state = match.State;
        var saved = match.Observation;
        var diagnostics = state is null ? [] : await db.HalftimeTrackingEvents.AsNoTracking()
            .Where(row => row.NbaGameId == nbaGameId && row.Revision >= state.FirstRevision && row.Revision <= state.Revision)
            .OrderByDescending(row => row.Revision).Take(50)
            .Select(row => new HalftimeDiagnostic(row.OccurredAtUtc, row.Stage, row.Level, row.Message)).ToArrayAsync(ct);
        return new HalftimeTrackingDetail(
            state?.Status ?? LegacyStatus(saved is not null, saved?.StatisticsJson is not null),
            state?.LastCheckedAtUtc ?? saved?.ObservedAtUtc, state?.AttemptCount ?? 0, state?.NextAttemptAtUtc,
            saved is null ? null : ToObservationDetail(saved), diagnostics);
    }

    public async Task<IReadOnlyDictionary<string, HalftimeTrackingSummary>> GetSummariesAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        if (ids.Count == 0)
            return new Dictionary<string, HalftimeTrackingSummary>();

        var rows = await (
            from fixture in FixturesWithTracking()
            where ids.Contains(fixture.Game.NbaGameId)
            join observation in db.HalftimeObservations.AsNoTracking() on fixture.Game.NbaGameId equals observation.NbaGameId into observations
            from observation in observations.DefaultIfEmpty()
            select new
            {
                fixture.Game.NbaGameId,
                Status = fixture.State == null ? null : fixture.State.Status,
                CheckedAt = fixture.State == null ? (DateTimeOffset?)null : fixture.State.LastCheckedAtUtc,
                HasObservation = observation != null,
                HasStatistics = observation != null && observation.StatisticsJson != null,
                ObservedAt = observation == null ? (DateTimeOffset?)null : observation.ObservedAtUtc
            }).ToArrayAsync(ct);
        return rows.ToDictionary(row => row.NbaGameId, row => new HalftimeTrackingSummary(
            row.Status ?? LegacyStatus(row.HasObservation, row.HasStatistics), row.CheckedAt ?? row.ObservedAt));
    }

    private IQueryable<FixtureWithTracking> FixturesWithTracking() =>
        from game in db.HalftimeGames.AsNoTracking()
        join state in db.HalftimeTrackingStates.AsNoTracking()
            on new { game.NbaGameId, game.HomeTeam, game.AwayTeam, game.ScheduledStartAtUtc }
            equals new { state.NbaGameId, HomeTeam = state.FixtureHomeTeam, AwayTeam = state.FixtureAwayTeam,
                ScheduledStartAtUtc = state.FixtureScheduledStartAtUtc } into tracking
        from state in tracking.DefaultIfEmpty()
        select new FixtureWithTracking { Game = game, State = state };

    private static bool MatchesFixture(HalftimeTrackingState state, HalftimeGame game) =>
        state.FixtureHomeTeam == game.HomeTeam && state.FixtureAwayTeam == game.AwayTeam
        && state.FixtureScheduledStartAtUtc == game.ScheduledStartAtUtc;

    private static string LegacyStatus(bool hasObservation, bool hasStatistics) =>
        !hasObservation ? "waiting" : hasStatistics ? "captured" : "partial";

    private static HalftimeObservationDetail ToObservationDetail(HalftimeObservation observation)
    {
        var stats = ReadJson<HalftimeBoxScore>(observation.StatisticsJson);
        return new HalftimeObservationDetail(observation.ConfirmedAtUtc, observation.ObservedAtUtc, observation.RecordedAtUtc,
            observation.HomeScore, observation.AwayScore, stats is { Home: not null, Away: not null } ? stats : null, observation.SourceUrl);
    }

    private static T? ReadJson<T>(string? json) where T : class
    {
        if (json is null) return null;
        try { return JsonSerializer.Deserialize<T>(json, JsonOptions); }
        catch (JsonException) { return null; }
    }

    private static string BoundedText(string value, int maxLength)
    {
        var length = Math.Min(value.Length, maxLength);
        if (length > 0 && char.IsHighSurrogate(value[length - 1])) length--;
        return string.Concat(value.Take(length).Select(character => char.IsControl(character) ? ' ' : character)).Trim();
    }

    private static string? SafeSourceUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort
        && uri.UserInfo.Length == 0 && uri.Host is "www.nba.com" or "nba.com" or "cdn.nba.com"
        && uri.GetLeftPart(UriPartial.Path) is { Length: <= 500 } url ? url : null;

    private sealed class FixtureWithTracking
    {
        public required HalftimeGame Game { get; init; }
        public HalftimeTrackingState? State { get; init; }
    }
}

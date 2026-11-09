using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Halftime;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Games;

internal sealed class BilyonerBrowserCaptureStore(NbaDbContext db, TimeProvider clock) : IBilyonerBrowserCaptureStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<BilyonerBrowserCaptureResponse>?> GetAsync(string nbaGameId, CancellationToken ct)
    {
        if (!await db.HalftimeGames.AnyAsync(row => row.NbaGameId == nbaGameId, ct))
            return null;

        var captures = await db.BilyonerBrowserCaptures.AsNoTracking().Where(row => row.NbaGameId == nbaGameId)
            .OrderByDescending(row => row.ObservedAtUtc).ThenBy(row => row.EventId).ToArrayAsync(ct);
        return captures.Select(row => new BilyonerBrowserCaptureResponse(
            row.EventId, row.SourceUrl, row.ObservedAtUtc, row.RecordedAtUtc, row.Team1IsHome,
            ReadMarkets(row.MarketsJson), row.Team1, row.Team2, row.BrowserClock)).ToArray();
    }

    public async Task<IReadOnlyList<BilyonerBrowserObservationResult>> RecordAsync(
        string nbaGameId, IReadOnlyList<BilyonerBrowserObservation> observations, CancellationToken ct)
    {
        var receivedAt = DatabaseUtc(clock.GetUtcNow());
        await using var transaction = await HalftimeGameWriteLock.AcquireAsync(db, ct, nbaGameId);
        var game = await db.HalftimeGames.SingleOrDefaultAsync(row => row.NbaGameId == nbaGameId, ct);
        if (game is null)
            return observations.Select(observation => Rejected(observation, "NBA maçı bulunamadı.")).ToArray();

        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM nba.halftime_tracking WHERE nba_game_id = {nbaGameId} FOR UPDATE;", ct);
        var tracking = await db.HalftimeTrackingStates.SingleOrDefaultAsync(row => row.NbaGameId == nbaGameId
            && row.FixtureHomeTeam == game.HomeTeam && row.FixtureAwayTeam == game.AwayTeam
            && row.FixtureScheduledStartAtUtc == game.ScheduledStartAtUtc, ct);

        var captures = db.BilyonerBrowserCaptures.Where(row => row.NbaGameId == nbaGameId);
        var matchedEventId = await captures.Select(row => row.EventId).FirstOrDefaultAsync(ct);
        var observedTimes = observations.Select(row => DatabaseUtc(row.ObservedAtUtc)).Distinct().ToArray();
        var matchingCaptures = await captures.Where(row => observedTimes.Contains(row.ObservedAtUtc)).ToListAsync(ct);
        var byKey = matchingCaptures.ToDictionary(row => (row.EventId, row.ObservedAtUtc));
        var results = new List<BilyonerBrowserObservationResult>(observations.Count);

        foreach (var observation in observations)
        {
            if (!BilyonerBrowserPilot.TeamsMatch(observation.Teams, game.HomeTeam, game.AwayTeam))
            {
                results.Add(Rejected(observation, "Bilyoner takımları kayıtlı NBA maçıyla eşleşmiyor."));
                continue;
            }
            if (matchedEventId is not null && observation.EventId != matchedEventId)
            {
                results.Add(Rejected(observation, "Bu NBA maçı farklı bir Bilyoner etkinliğine bağlı."));
                continue;
            }

            var observedAt = DatabaseUtc(observation.ObservedAtUtc);
            var key = (observation.EventId, observedAt);
            if (byKey.TryGetValue(key, out var prior))
            {
                results.Add(SameCapture(prior, observation)
                    ? new(observation.ObservedAtUtc, "duplicate")
                    : Rejected(observation, "Aynı gözlem zamanı farklı oran bilgisiyle kayıtlı."));
                continue;
            }

            if (observation.ObservedAtUtc < game.ScheduledStartAtUtc || observedAt > receivedAt
                || observation.ObservedAtUtc < tracking?.HalftimeConfirmedAtUtc
                || observation.ObservedAtUtc >= tracking?.FirstSecondHalfAtUtc)
            {
                results.Add(Rejected(observation, "Gözlem NBA devre aralığında değil."));
                continue;
            }

            if (tracking is not { HalftimeConfirmedAtUtc: { } confirmed, LastConfirmedHalftimeAtUtc: { } verified }
                || observation.ObservedAtUtc > verified)
            {
                results.Add(CanStillVerify(tracking)
                    ? new(observation.ObservedAtUtc, "pending", "Gözlem saati için NBA devre teyidi bekleniyor.")
                    : Rejected(observation, "Gözlem saati NBA devresiyle doğrulanamadı."));
                continue;
            }

            var recordedAt = DatabaseUtc(clock.GetUtcNow());
            var capture = new BilyonerBrowserCapture
            {
                NbaGameId = nbaGameId,
                EventId = observation.EventId,
                SourceUrl = observation.SourceUrl,
                Team1 = observation.Teams[0],
                Team2 = observation.Teams[1],
                Team1IsHome = BilyonerBrowserPilot.TeamsMatch([observation.Teams[0], game.AwayTeam], game.HomeTeam, game.AwayTeam),
                BrowserClock = observation.Clock,
                ObservedAtUtc = observedAt,
                ReceivedAtUtc = receivedAt,
                NbaConfirmedAtUtc = confirmed,
                NbaVerifiedAtUtc = verified,
                RecordedAtUtc = new[] { recordedAt, receivedAt, verified }.Max(),
                MarketsJson = JsonSerializer.Serialize(observation.Markets, JsonOptions)
            };
            db.BilyonerBrowserCaptures.Add(capture);
            byKey.Add(key, capture);
            matchedEventId = capture.EventId;
            results.Add(new(observation.ObservedAtUtc, "saved"));
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return results;
    }

    private static bool CanStillVerify(HalftimeTrackingState? tracking) => tracking is null
        || tracking.FirstSecondHalfAtUtc is null && (tracking.Status is "waiting" or "watching" or "source-error"
            || tracking is { Status: "captured", NextAttemptAtUtc: not null });

    private static bool SameCapture(BilyonerBrowserCapture prior, BilyonerBrowserObservation observation)
    {
        if (prior.SourceUrl != observation.SourceUrl || prior.Team1 != observation.Teams[0]
            || prior.Team2 != observation.Teams[1] || prior.BrowserClock != observation.Clock)
            return false;

        var markets = ReadMarkets(prior.MarketsJson);
        return SameRows(markets.Totals, observation.Markets.Totals)
            && SameRows(markets.Handicaps, observation.Markets.Handicaps);
    }

    private static BilyonerBrowserMarkets ReadMarkets(string json) =>
        JsonSerializer.Deserialize<BilyonerBrowserMarkets>(json, JsonOptions)
        ?? throw new InvalidOperationException("A stored Bilyoner capture must contain a markets object.");

    private static bool SameRows<T>(IReadOnlyList<T?>? prior, IReadOnlyList<T?>? current) where T : class =>
        prior is null ? current is null : current is not null && prior.SequenceEqual(current);

    private static BilyonerBrowserObservationResult Rejected(BilyonerBrowserObservation observation, string message) =>
        new(observation.ObservedAtUtc, "rejected", message);

    private static DateTimeOffset DatabaseUtc(DateTimeOffset timestamp) =>
        new(timestamp.UtcTicks - timestamp.UtcTicks % 10, TimeSpan.Zero);
}

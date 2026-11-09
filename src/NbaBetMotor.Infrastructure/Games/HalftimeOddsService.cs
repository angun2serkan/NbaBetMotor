using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Halftime;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.Games;

internal sealed class HalftimeOddsService(NbaDbContext db, TimeProvider clock) : IHalftimeOddsService
{
    public async Task<IReadOnlyList<HalftimeGameResponse>> GetGamesAsync(
        DateTimeOffset from, DateTimeOffset until, CancellationToken ct) =>
        await WithGameSummary(db.HalftimeGames.Where(game => game.ScheduledStartAtUtc >= from && game.ScheduledStartAtUtc < until))
            .ToArrayAsync(ct);

    public async Task<HalftimeGameResponse?> RegisterGameAsync(
        string nbaGameId, string homeTeam, string awayTeam, DateTimeOffset scheduledStartAtUtc, CancellationToken ct)
    {
        await using var transaction = await HalftimeGameWriteLock.AcquireAsync(db, ct, nbaGameId);
        var existing = await GetGameAsync(nbaGameId, ct);
        if (existing is not null)
            return SameGame(existing) ? existing : null;

        db.HalftimeGames.Add(new HalftimeGame
        {
            NbaGameId = nbaGameId,
            HomeTeam = homeTeam,
            AwayTeam = awayTeam,
            ScheduledStartAtUtc = scheduledStartAtUtc,
            GameId = await ResolveCanonicalGameAsync(nbaGameId, ct)
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return new(nbaGameId, homeTeam, awayTeam, scheduledStartAtUtc, null, null, 0);

        bool SameGame(HalftimeGameResponse game) =>
            string.Equals(game.HomeTeam, homeTeam, StringComparison.OrdinalIgnoreCase)
            && string.Equals(game.AwayTeam, awayTeam, StringComparison.OrdinalIgnoreCase)
            && game.ScheduledStartAtUtc == scheduledStartAtUtc;
    }

    public async Task<(HalftimeGameChangeStatus Status, HalftimeGameResponse? Game)> UpdateGameAsync(
        string originalNbaGameId, string nbaGameId, string homeTeam, string awayTeam, DateTimeOffset scheduledStartAtUtc, CancellationToken ct)
    {
        await using var transaction = await HalftimeGameWriteLock.AcquireAsync(db, ct, originalNbaGameId, nbaGameId);
        var game = await db.HalftimeGames.AsTracking().SingleOrDefaultAsync(row => row.NbaGameId == originalNbaGameId, ct);
        if (game is null)
            return (HalftimeGameChangeStatus.UnknownGame, null);
        if (await HasProtectedObservationAsync(originalNbaGameId, ct))
            return (HalftimeGameChangeStatus.LiveObservation, null);

        var rekey = nbaGameId != originalNbaGameId;
        if (rekey && await db.HalftimeGames.AnyAsync(row => row.NbaGameId == nbaGameId, ct))
            return (HalftimeGameChangeStatus.IdentityConflict, null);

        var observations = db.ManualHalftimeOddsObservations.Where(row => row.NbaGameId == originalNbaGameId);
        if (await observations.AnyAsync(row => row.ObservedAtUtc < scheduledStartAtUtc, ct))
            return (HalftimeGameChangeStatus.AfterObservedOdds, null);

        if (string.Equals(game.HomeTeam, awayTeam, StringComparison.OrdinalIgnoreCase)
            && string.Equals(game.AwayTeam, homeTeam, StringComparison.OrdinalIgnoreCase))
        {
            var handicaps = observations.Where(row => row.Team1IsHome.HasValue);
            var latestRevision = await handicaps.Select(row => (DateTimeOffset?)row.RecordedAtUtc).MaxAsync(ct);
            if (latestRevision is { } latest)
            {
                var recordedAt = NextRecordedAt(latest);
                await handicaps.ExecuteUpdateAsync(setters => setters
                    .SetProperty(row => row.Team1IsHome, row => !row.Team1IsHome)
                    .SetProperty(row => row.RecordedAtUtc, recordedAt), ct);
            }
        }

        if (rekey)
        {
            var canonicalGameId = await ResolveCanonicalGameAsync(nbaGameId, ct);
            if (canonicalGameId is not null && await db.HalftimeGames.AnyAsync(
                row => row.NbaGameId != originalNbaGameId && row.GameId == canonicalGameId, ct))
                return (HalftimeGameChangeStatus.IdentityConflict, null);

            // Insert the corrected key first. Attach its canonical link only after the old row is gone.
            var replacement = new HalftimeGame
            {
                NbaGameId = nbaGameId,
                HomeTeam = homeTeam,
                AwayTeam = awayTeam,
                ScheduledStartAtUtc = scheduledStartAtUtc
            };
            db.HalftimeGames.Add(replacement);
            await db.SaveChangesAsync(ct);
            await observations.ExecuteUpdateAsync(setters => setters.SetProperty(row => row.NbaGameId, nbaGameId), ct);
            db.HalftimeGames.Remove(game);
            await db.SaveChangesAsync(ct);
            replacement.GameId = canonicalGameId;
        }
        else
        {
            if (game.HomeTeam != homeTeam || game.AwayTeam != awayTeam || game.ScheduledStartAtUtc != scheduledStartAtUtc)
            {
                await db.HalftimeTrackingEvents.Where(row => row.NbaGameId == nbaGameId).ExecuteDeleteAsync(ct);
                await db.HalftimeTrackingStates.Where(row => row.NbaGameId == nbaGameId).ExecuteDeleteAsync(ct);
            }
            game.HomeTeam = homeTeam;
            game.AwayTeam = awayTeam;
            game.ScheduledStartAtUtc = scheduledStartAtUtc;
            game.IsScheduleManaged = false;
        }

        await db.SaveChangesAsync(ct);
        var summary = await GetGameAsync(nbaGameId, ct);
        await transaction.CommitAsync(ct);
        return (HalftimeGameChangeStatus.Changed, summary);
    }

    public async Task<HalftimeGameChangeStatus> DeleteGameAsync(string nbaGameId, int expectedOddsObservationCount, CancellationToken ct)
    {
        await using var transaction = await HalftimeGameWriteLock.AcquireAsync(db, ct, nbaGameId);
        var game = await db.HalftimeGames.SingleOrDefaultAsync(row => row.NbaGameId == nbaGameId, ct);
        if (game is null)
            return HalftimeGameChangeStatus.UnknownGame;
        if (await HasProtectedObservationAsync(nbaGameId, ct))
            return HalftimeGameChangeStatus.LiveObservation;

        var observations = db.ManualHalftimeOddsObservations.Where(row => row.NbaGameId == nbaGameId);
        if (await observations.CountAsync(ct) != expectedOddsObservationCount)
            return HalftimeGameChangeStatus.OddsCountChanged;

        await observations.ExecuteDeleteAsync(ct);
        db.HalftimeGames.Remove(game);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return HalftimeGameChangeStatus.Changed;
    }

    public async Task<IReadOnlyList<HalftimeOddsResponse>?> GetOddsAsync(string nbaGameId, CancellationToken ct)
    {
        if (!await db.HalftimeGames.AnyAsync(game => game.NbaGameId == nbaGameId, ct))
            return null;

        var observations = await Observations().Where(row => row.NbaGameId == nbaGameId)
            .OrderByDescending(row => row.ObservedAtUtc).ThenByDescending(row => row.RecordedAtUtc)
            .ThenBy(row => row.SubmissionId).ToListAsync(ct);
        return observations.Select(ToResponse).ToArray();
    }

    public async Task<(HalftimeOddsSaveStatus Status, HalftimeOddsResponse? Observation)> SaveOddsAsync(
        string nbaGameId, HalftimeOddsSubmission submission, CancellationToken ct)
    {
        await using var transaction = await HalftimeGameWriteLock.AcquireAsync(db, ct, nbaGameId);
        var existing = await GetSubmissionAsync(submission.SubmissionId, ct);
        if (existing is not null)
            return CompareSubmission(existing, nbaGameId, submission);

        var scheduledStart = await db.HalftimeGames.Where(game => game.NbaGameId == nbaGameId)
            .Select(game => (DateTimeOffset?)game.ScheduledStartAtUtc).SingleOrDefaultAsync(ct);
        if (scheduledStart is null)
            return (HalftimeOddsSaveStatus.UnknownGame, null);
        if (submission.ObservedAtUtc < scheduledStart.Value)
            return (HalftimeOddsSaveStatus.BeforeTipoff, null);

        var observation = CreateObservation(nbaGameId, submission, NextRecordedAt());
        db.ManualHalftimeOddsObservations.Add(observation);

        try
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return (HalftimeOddsSaveStatus.Saved, ToResponse(observation));
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            // A submission ID can also be used in a concurrent request for a different game.
            db.ChangeTracker.Clear();
            existing = await GetSubmissionAsync(submission.SubmissionId, ct);
            if (existing is null) throw;
            return CompareSubmission(existing, nbaGameId, submission);
        }
    }

    public async Task<(HalftimeOddsSaveStatus Status, HalftimeOddsResponse? Observation)> UpdateOddsAsync(
        string nbaGameId, HalftimeOddsSubmission submission, DateTimeOffset expectedRecordedAtUtc, CancellationToken ct)
    {
        await using var transaction = await HalftimeGameWriteLock.AcquireAsync(db, ct, nbaGameId);
        var observation = FindSubmission(nbaGameId, submission.SubmissionId);
        var recordedAt = await observation.Select(row => (DateTimeOffset?)row.RecordedAtUtc).SingleOrDefaultAsync(ct);
        if (recordedAt is null)
            return (HalftimeOddsSaveStatus.UnknownObservation, null);
        if (recordedAt != expectedRecordedAtUtc)
            return (HalftimeOddsSaveStatus.StaleObservation, null);

        var scheduledStart = await db.HalftimeGames.Where(game => game.NbaGameId == nbaGameId)
            .Select(game => game.ScheduledStartAtUtc).SingleAsync(ct);
        if (submission.ObservedAtUtc < scheduledStart)
            return (HalftimeOddsSaveStatus.BeforeTipoff, null);

        var updated = CreateObservation(nbaGameId, submission, NextRecordedAt(expectedRecordedAtUtc));
        var updatedCount = await observation.Where(row => row.RecordedAtUtc == expectedRecordedAtUtc)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(row => row.ObservedAtUtc, updated.ObservedAtUtc)
                .SetProperty(row => row.RecordedAtUtc, updated.RecordedAtUtc)
                .SetProperty(row => row.Team1IsHome, updated.Team1IsHome), ct);
        if (updatedCount == 0)
            return (HalftimeOddsSaveStatus.StaleObservation, null);

        await db.ManualHalftimeOddsLines.Where(row => row.SubmissionId == submission.SubmissionId).ExecuteDeleteAsync(ct);
        db.ManualHalftimeOddsLines.AddRange(updated.Lines);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (HalftimeOddsSaveStatus.Saved, ToResponse(updated));
    }

    public async Task<HalftimeOddsSaveStatus> DeleteOddsAsync(
        string nbaGameId, Guid submissionId, DateTimeOffset expectedRecordedAtUtc, CancellationToken ct)
    {
        await using var transaction = await HalftimeGameWriteLock.AcquireAsync(db, ct, nbaGameId);
        var observation = FindSubmission(nbaGameId, submissionId);
        if (await observation.Where(row => row.RecordedAtUtc == expectedRecordedAtUtc).ExecuteDeleteAsync(ct) == 0)
            return await observation.AnyAsync(ct) ? HalftimeOddsSaveStatus.StaleObservation : HalftimeOddsSaveStatus.UnknownObservation;

        await transaction.CommitAsync(ct);
        return HalftimeOddsSaveStatus.Saved;
    }

    private async Task<bool> HasProtectedObservationAsync(string nbaGameId, CancellationToken ct) =>
        await db.HalftimeObservations.AnyAsync(row => row.NbaGameId == nbaGameId, ct)
        || await db.BilyonerBrowserCaptures.AnyAsync(row => row.NbaGameId == nbaGameId, ct);

    private Task<long?> ResolveCanonicalGameAsync(string nbaGameId, CancellationToken ct) =>
        db.GameExternalIds.Where(alias => alias.Provider == SourceProviders.Nba && alias.ExternalId == nbaGameId)
            .Select(alias => (long?)alias.GameId).SingleOrDefaultAsync(ct);

    private IQueryable<ManualHalftimeOddsObservation> FindSubmission(string nbaGameId, Guid submissionId) =>
        db.ManualHalftimeOddsObservations.Where(row => row.NbaGameId == nbaGameId && row.SubmissionId == submissionId);

    private DateTimeOffset NextRecordedAt(DateTimeOffset? previous = null)
    {
        var now = clock.GetUtcNow();
        now = now.AddTicks(-(now.Ticks % 10));
        return previous is { } value && now <= value ? value.AddTicks(10) : now;
    }

    private static ManualHalftimeOddsObservation CreateObservation(
        string nbaGameId, HalftimeOddsSubmission submission, DateTimeOffset recordedAt) =>
        new()
        {
            SubmissionId = submission.SubmissionId,
            NbaGameId = nbaGameId,
            ObservedAtUtc = submission.ObservedAtUtc,
            RecordedAtUtc = recordedAt,
            Team1IsHome = submission.Team1IsHome,
            Lines = submission.Totals.Select((line, index) => new ManualHalftimeOddsLine
                {
                    SubmissionId = submission.SubmissionId,
                    LineNo = (short)(index + 1),
                    Market = "total",
                    Line = line.Line,
                    UnderOdds = line.UnderOdds,
                    OverOdds = line.OverOdds
                })
                .Concat(submission.Handicaps.Select((line, index) => new ManualHalftimeOddsLine
                {
                    SubmissionId = submission.SubmissionId,
                    LineNo = (short)(submission.Totals.Count + index + 1),
                    Market = "handicap",
                    Line = line.Line,
                    HandicapSide = line.Side,
                    Team1Odds = line.Hms1Odds,
                    Team2Odds = line.Hms2Odds
                })).ToList()
        };

    private IQueryable<HalftimeGameResponse> WithGameSummary(IQueryable<HalftimeGame> matches) =>
        from game in matches.AsNoTracking()
        join snapshot in db.HalftimeObservations on game.NbaGameId equals snapshot.NbaGameId into snapshots
        from snapshot in snapshots.DefaultIfEmpty()
        orderby game.ScheduledStartAtUtc, game.NbaGameId
        select new HalftimeGameResponse(
            game.NbaGameId, game.HomeTeam, game.AwayTeam, game.ScheduledStartAtUtc,
            snapshot == null ? null : snapshot.HomeScore, snapshot == null ? null : snapshot.AwayScore,
            db.ManualHalftimeOddsObservations.Count(row => row.NbaGameId == game.NbaGameId), snapshot != null, null, null,
            db.BilyonerBrowserCaptures.Count(row => row.NbaGameId == game.NbaGameId));

    private Task<HalftimeGameResponse?> GetGameAsync(string nbaGameId, CancellationToken ct) =>
        WithGameSummary(db.HalftimeGames.Where(game => game.NbaGameId == nbaGameId)).SingleOrDefaultAsync(ct);

    private IQueryable<ManualHalftimeOddsObservation> Observations() =>
        db.ManualHalftimeOddsObservations.AsNoTracking().Include(row => row.Lines);

    private Task<ManualHalftimeOddsObservation?> GetSubmissionAsync(Guid submissionId, CancellationToken ct) =>
        Observations().SingleOrDefaultAsync(row => row.SubmissionId == submissionId, ct);

    private static (HalftimeOddsSaveStatus, HalftimeOddsResponse?) CompareSubmission(
        ManualHalftimeOddsObservation existing, string nbaGameId, HalftimeOddsSubmission submission)
    {
        var response = ToResponse(existing);
        return existing.NbaGameId == nbaGameId
            && response.ObservedAtUtc == submission.ObservedAtUtc
            && response.Team1IsHome == submission.Team1IsHome
            && response.Totals.SequenceEqual(submission.Totals)
            && response.Handicaps.SequenceEqual(submission.Handicaps)
            ? (HalftimeOddsSaveStatus.Saved, response)
            : (HalftimeOddsSaveStatus.SubmissionConflict, null);
    }

    private static HalftimeOddsResponse ToResponse(ManualHalftimeOddsObservation observation)
    {
        var lines = observation.Lines.OrderBy(line => line.LineNo).ToArray();
        return new(observation.SubmissionId, observation.ObservedAtUtc, observation.RecordedAtUtc, observation.Team1IsHome,
            lines.Where(line => line.Market == "total").Select(line => new TotalOddsLine(line.Line, line.UnderOdds, line.OverOdds)).ToArray(),
            lines.Where(line => line.Market == "handicap")
                .Select(line => new HandicapOddsLine(line.Line, line.HandicapSide!, line.Team1Odds, line.Team2Odds)).ToArray());
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };
}

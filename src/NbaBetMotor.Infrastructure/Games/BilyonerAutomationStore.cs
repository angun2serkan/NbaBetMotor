using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Halftime;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Games;

internal sealed class BilyonerAutomationStore(NbaDbContext db, TimeProvider clock) : IBilyonerAutomationStore
{
    private static readonly string[] TerminalStatuses = ["missed", "partial", "expired", "postponed"];

    public Task<bool> GetEnabledAsync(CancellationToken ct) =>
        db.BilyonerAutomationStates.AnyAsync(row => row.Id == 1 && row.Enabled, ct);

    public async Task<BilyonerAutomationSettings> GetSettingsAsync(CancellationToken ct) =>
        await db.BilyonerAutomationStates.AsNoTracking()
            .Select(row => new BilyonerAutomationSettings(row.Enabled, row.LastBrowserSeenAtUtc)).SingleOrDefaultAsync(ct)
        ?? new(false, null);

    public async Task SetEnabledAsync(bool enabled, CancellationToken ct) =>
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO nba.bilyoner_automation_state (id, enabled) VALUES (1, {enabled})
            ON CONFLICT (id) DO UPDATE SET enabled = EXCLUDED.enabled;
            """, ct);

    public async Task<IReadOnlyList<BilyonerWorkFixture>> GetWorkAsync(DateTimeOffset now, CancellationToken ct)
    {
        var windowStart = now.AddHours(-6);
        var until = now.AddHours(24);
        return await (from fixture in FixturesWithTracking(windowStart, until)
            where fixture.Game.ScheduledStartAtUtc > windowStart && (fixture.Tracking == null
                || fixture.Tracking.FirstSecondHalfAtUtc == null && !TerminalStatuses.Contains(fixture.Tracking.Status))
            orderby fixture.Game.ScheduledStartAtUtc, fixture.Game.NbaGameId
            select new BilyonerWorkFixture(fixture.Game.NbaGameId, fixture.Game.HomeTeam, fixture.Game.AwayTeam,
                fixture.Game.ScheduledStartAtUtc, fixture.Tracking == null ? null : fixture.Tracking.Status)).ToArrayAsync(ct);
    }

    public async Task<IReadOnlyList<BilyonerBrowserJobStatus>> GetJobsAsync(DateTimeOffset windowStart, DateTimeOffset until, CancellationToken ct)
    {
        var expiredBefore = clock.GetUtcNow().AddHours(-6);
        var rows = await (from fixture in FixturesWithTracking(windowStart, until)
            join job in db.BilyonerBrowserJobs.AsNoTracking() on fixture.Game.NbaGameId equals job.NbaGameId into jobs
            from job in jobs.DefaultIfEmpty()
            let finished = fixture.Tracking != null && (fixture.Tracking.FirstSecondHalfAtUtc != null
                || TerminalStatuses.Contains(fixture.Tracking.Status))
            let expired = fixture.Game.ScheduledStartAtUtc <= expiredBefore
            where job != null || finished || expired
            let count = db.BilyonerBrowserCaptures.Count(row => row.NbaGameId == fixture.Game.NbaGameId)
            select new
            {
                fixture.Game.NbaGameId, Finished = finished, Expired = expired, Count = count,
                Status = job == null ? null : job.Status,
                Error = job == null ? null : job.Error,
                LastSnapshotAtUtc = job == null ? null : job.LastSnapshotAtUtc,
                UpdatedAtUtc = job == null ? (DateTimeOffset?)null : job.UpdatedAtUtc,
                NbaStatus = fixture.Tracking == null ? null : fixture.Tracking!.Status
            }).ToArrayAsync(ct);
        return rows.Select(row => new BilyonerBrowserJobStatus(row.NbaGameId,
            ClosedStatus(row.Finished, row.Expired, row.NbaStatus, row.Count) ?? row.Status!,
            row.LastSnapshotAtUtc, row.Count, row.Error, row.UpdatedAtUtc)).ToArray();
    }

    public async Task RecordHeartbeatAsync(IReadOnlyList<BilyonerBrowserJobReport> jobs, DateTimeOffset now, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO nba.bilyoner_automation_state (id, enabled, last_browser_seen_at_utc) VALUES (1, false, {now})
            ON CONFLICT (id) DO UPDATE SET last_browser_seen_at_utc =
                greatest(bilyoner_automation_state.last_browser_seen_at_utc, EXCLUDED.last_browser_seen_at_utc);
            """, ct);
        if (jobs.Count > 0)
        {
            var report = JsonSerializer.Serialize(jobs.Select(job => new
            {
                nba_game_id = job.NbaGameId, status = job.Status, last_snapshot_at_utc = job.LastSnapshotAtUtc,
                error = job.Error
            }));
            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO nba.bilyoner_browser_jobs (nba_game_id, status, last_snapshot_at_utc, error, updated_at_utc)
                SELECT j.nba_game_id, j.status, j.last_snapshot_at_utc, j.error, {now}
                FROM jsonb_to_recordset(CAST({report} AS jsonb))
                    AS j(nba_game_id text, status text, last_snapshot_at_utc timestamptz, error text)
                JOIN nba.halftime_games g ON g.nba_game_id = j.nba_game_id
                WHERE g.scheduled_start_at_utc >= {now.AddHours(-8)} AND g.scheduled_start_at_utc < {now.AddHours(26)}
                ON CONFLICT (nba_game_id) DO UPDATE SET status = EXCLUDED.status,
                    last_snapshot_at_utc = greatest(bilyoner_browser_jobs.last_snapshot_at_utc, EXCLUDED.last_snapshot_at_utc),
                    error = EXCLUDED.error, updated_at_utc = EXCLUDED.updated_at_utc
                WHERE bilyoner_browser_jobs.updated_at_utc <= EXCLUDED.updated_at_utc;
                """, ct);
        }
        await transaction.CommitAsync(ct);
    }

    private IQueryable<Fixture> FixturesWithTracking(DateTimeOffset windowStart, DateTimeOffset until) =>
        from game in db.HalftimeGames.AsNoTracking()
        where game.ScheduledStartAtUtc >= windowStart && game.ScheduledStartAtUtc < until
        join tracking in db.HalftimeTrackingStates.AsNoTracking()
            on new { game.NbaGameId, game.HomeTeam, game.AwayTeam, game.ScheduledStartAtUtc }
            equals new { tracking.NbaGameId, HomeTeam = tracking.FixtureHomeTeam, AwayTeam = tracking.FixtureAwayTeam,
                ScheduledStartAtUtc = tracking.FixtureScheduledStartAtUtc } into trackingRows
        from tracking in trackingRows.DefaultIfEmpty()
        select new Fixture { Game = game, Tracking = tracking };

    private static string? ClosedStatus(bool finished, bool expired, string? nbaStatus, int count)
    {
        if (nbaStatus == "postponed") return "postponed";
        if (!finished && !expired) return null;
        if (count > 0) return "completed";
        return !finished || nbaStatus == "expired" ? "expired" : "second-half";
    }

    private sealed class Fixture
    {
        public required HalftimeGame Game { get; init; }
        public HalftimeTrackingState? Tracking { get; init; }
    }
}

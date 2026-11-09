using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Halftime;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Games;

internal sealed class HalftimeScheduleStore(NbaDbContext db) : IHalftimeScheduleStore
{
    public async Task ImportAsync(IReadOnlyList<NbaScheduledFixture> fixtures, CancellationToken ct)
    {
        if (fixtures.Count == 0) return;

        var ids = fixtures.Select(fixture => fixture.NbaGameId).ToArray();
        await using var transaction = await HalftimeGameWriteLock.AcquireAsync(db, ct, ids);
        var existing = await db.HalftimeGames.AsTracking().Where(game => ids.Contains(game.NbaGameId))
            .ToDictionaryAsync(game => game.NbaGameId, ct);
        var newIds = ids.Where(id => !existing.ContainsKey(id)).ToArray();
        if (newIds.Length > 0)
        {
            var canonical = await db.GameExternalIds.Where(alias => alias.Provider == SourceProviders.Nba && newIds.Contains(alias.ExternalId))
                .ToDictionaryAsync(alias => alias.ExternalId, alias => alias.GameId, ct);
            var canonicalIds = canonical.Values.ToArray();
            var attached = (await db.HalftimeGames.Where(game => game.GameId.HasValue && canonicalIds.Contains(game.GameId.Value))
                .Select(game => game.GameId!.Value).ToArrayAsync(ct)).ToHashSet();
            foreach (var fixture in fixtures.Where(fixture => !existing.ContainsKey(fixture.NbaGameId)))
            {
                db.HalftimeGames.Add(new HalftimeGame
                {
                    NbaGameId = fixture.NbaGameId,
                    HomeTeam = fixture.HomeTeam,
                    AwayTeam = fixture.AwayTeam,
                    ScheduledStartAtUtc = fixture.ScheduledStartAtUtc.ToUniversalTime(),
                    GameId = canonical.TryGetValue(fixture.NbaGameId, out var id) && attached.Add(id) ? id : null,
                    IsScheduleManaged = true
                });
            }
        }

        var changed = fixtures.Where(fixture => existing.TryGetValue(fixture.NbaGameId, out var game) && game.IsScheduleManaged
            && (game.HomeTeam != fixture.HomeTeam || game.AwayTeam != fixture.AwayTeam || game.ScheduledStartAtUtc != fixture.ScheduledStartAtUtc)).ToArray();
        if (changed.Length > 0)
        {
            var changedIds = changed.Select(fixture => fixture.NbaGameId).ToArray();
            var protectedIds = (await db.HalftimeObservations.Select(row => row.NbaGameId)
                .Union(db.BilyonerBrowserCaptures.Select(row => row.NbaGameId))
                .Union(db.ManualHalftimeOddsObservations.Select(row => row.NbaGameId))
                .Where(id => changedIds.Contains(id)).ToArrayAsync(ct)).ToHashSet(StringComparer.Ordinal);
            var rescheduled = changed.Where(fixture => !protectedIds.Contains(fixture.NbaGameId)).ToArray();
            if (rescheduled.Length > 0)
            {
                var rescheduledIds = rescheduled.Select(fixture => fixture.NbaGameId).ToArray();
                await db.HalftimeTrackingEvents.Where(row => rescheduledIds.Contains(row.NbaGameId)).ExecuteDeleteAsync(ct);
                await db.HalftimeTrackingStates.Where(row => rescheduledIds.Contains(row.NbaGameId)).ExecuteDeleteAsync(ct);
                foreach (var fixture in rescheduled)
                {
                    var game = existing[fixture.NbaGameId];
                    game.HomeTeam = fixture.HomeTeam;
                    game.AwayTeam = fixture.AwayTeam;
                    game.ScheduledStartAtUtc = fixture.ScheduledStartAtUtc.ToUniversalTime();
                }
            }
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}

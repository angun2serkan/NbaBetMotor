using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.Games;

internal static class HalftimeGameWriteLock
{
    public static async Task<IDbContextTransaction> AcquireAsync(NbaDbContext db, CancellationToken ct, params string[] nbaGameIds)
    {
        var transaction = await db.Database.BeginTransactionAsync(ct);
        try
        {
            foreach (var nbaGameId in nbaGameIds.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                // The advisory lock also covers missing IDs. The row lock excludes concurrent FK inserts.
                var key = "halftime-game:" + nbaGameId;
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0));", ct);
                await db.Database.ExecuteSqlInterpolatedAsync(
                    $"SELECT 1 FROM nba.halftime_games WHERE nba_game_id = {nbaGameId} FOR UPDATE;", ct);
            }
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}

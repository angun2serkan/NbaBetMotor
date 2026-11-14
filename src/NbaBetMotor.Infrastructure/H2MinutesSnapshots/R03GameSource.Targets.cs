using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

public static partial class R03GameSource
{
    /// <summary>Reads regulation outcome rows for scoring after the input has been frozen. A missing
    /// dictionary entry means both quarters are absent. Callers must never infer zero from absence.</summary>
    public static async Task<IReadOnlyDictionary<(long GameId, long PlayerId), R03Target>> ReadTargetsAsync(
        NbaDbContext db, long[] gameIds, CancellationToken token)
    {
        var quarters = await db.PlayerBoxScores.AsNoTracking().Where(row => gameIds.Contains(row.GameId)
            && (row.ScopeNo == 3 || row.ScopeNo == 4)).ToDictionaryAsync(row => (row.GameId,row.PlayerId,row.ScopeNo), token);
        var roster = await Roster(db, gameIds, token);
        await SupplementQuarterRows(db, gameIds, 3, roster, quarters, token);
        var result = new Dictionary<(long GameId, long PlayerId), R03Target>();
        foreach (var player in quarters.Values.GroupBy(row => (row.GameId, row.PlayerId)))
        {
            token.ThrowIfCancellationRequested();
            var first = player.FirstOrDefault(row => row.ScopeNo == 3);
            var second = player.FirstOrDefault(row => row.ScopeNo == 4);
            var half = ScopeProjector.ProjectHalf(player.Key.GameId, CardScope.H2, PeriodInput(first), PeriodInput(second),
                out var q3Stats, out var q4Stats);
            var issues = half.Issues.Where(i => i.MetricKey == "secondsPlayed" || i.Code is
                    "missing_period" or "incomplete_period_coverage" or "nonappearance_conflict")
                .Select(i => i.ScopeNo.HasValue ? $"q{i.ScopeNo}_{i.Code}" : i.Code).ToList();
            if (q3Stats?.SecondsPlayed == null || q4Stats?.SecondsPlayed == null) issues.Add("missing_h2_seconds");
            result.Add(player.Key, new(player.Key.GameId, player.First().TeamSeasonId, player.Key.PlayerId,
                q3Stats?.SecondsPlayed, q4Stats?.SecondsPlayed, first?.SourceSnapshotId, second?.SourceSnapshotId,
                issues.Distinct().Order(StringComparer.Ordinal).ToArray()));
        }
        return result;
    }
}

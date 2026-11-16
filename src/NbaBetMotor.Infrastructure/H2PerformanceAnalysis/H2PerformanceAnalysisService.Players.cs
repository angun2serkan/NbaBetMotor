using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Infrastructure.H2MinutesSnapshots;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;

namespace NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

public sealed partial class H2PerformanceAnalysisService
{
    public async Task<H2MinutesPage<H2PerformancePlayer>> PlayersAsync(Guid id, int year, int page,
        int pageSize, string? search, CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100 || search?.Length > 150)
            throw new H2MinutesStudyValidationException("Geçerli bir sayfa, 1–100 satır ve en fazla 150 karakterlik arama girin.");
        var snapshotId = await SnapshotId(id, year, ct);
        var pattern = search?.Trim() ?? "";
        long? playerId = long.TryParse(pattern, out var parsedId) ? parsedId : null;
        // The compact per-game player index keeps the large forecast packets out of list queries.
        var index = db.Database.SqlQuery<H2PerformancePlayer>($"""
            SELECT g.game_id AS "GameId", g.game_date AS "GameDate", p."teamSeasonId" AS "TeamSeasonId",
                p."playerId" AS "PlayerId", p."playerName" AS "PlayerName", p."group" AS "Group",
                p."h1Seconds" AS "H1Seconds", p."combinedSeconds" AS "CombinedSeconds", NULL::int AS "ActualH2Seconds"
            FROM ml.h2_performance_games g
            CROSS JOIN LATERAL jsonb_to_recordset(g.player_index) AS p("teamSeasonId" bigint, "playerId" bigint,
                "playerName" text, "group" text, "h1Seconds" integer, "combinedSeconds" double precision)
            WHERE g.run_id = {id} AND g.season_end_year = {year}
                AND ({pattern} = '' OR p."playerId" = {playerId}::bigint OR
                    ({playerId}::bigint IS NULL AND strpos(lower(p."playerName"), lower({pattern})) > 0))
            """);
        var total = await index.CountAsync(ct);
        if ((long)(page - 1) * pageSize >= total) return new([], page, pageSize, total);
        var rows = await index.OrderBy(p => p.GameDate).ThenBy(p => p.GameId).ThenBy(p => p.PlayerId)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(ct);
        var actual = await Actuals(snapshotId, rows.Select(r => r.GameId).Distinct().ToArray(), ct);
        return new(rows.Select(r => r with { ActualH2Seconds = actual[(r.GameId, r.PlayerId)] }).ToArray(), page, pageSize, total);
    }

    public async Task<H2PerformancePlayerDetail> PlayerAsync(Guid id, int year, long gameId, long playerId, CancellationToken ct)
    {
        var snapshotId = await SnapshotId(id, year, ct);
        var packet = await db.H2PerformanceGames.AsNoTracking()
            .SingleOrDefaultAsync(g => g.RunId == id && g.SeasonEndYear == year && g.GameId == gameId, ct)
            ?? throw new KeyNotFoundException();
        var row = H2PerformanceArchive.Unpack(packet).SingleOrDefault(r => r.PlayerId == playerId) ?? throw new KeyNotFoundException();
        var actual = await Actuals(snapshotId, [gameId], ct);
        return new(JsonSerializer.SerializeToElement(row, H2RoleArchive.Json), actual[(gameId, playerId)], R08Engine.MetricKeys);
    }

    private async Task<Guid> SnapshotId(Guid id, int year, CancellationToken ct)
    {
        if (!H2MinutesStudyProtocol.Current.SeasonEndYears.Contains(year))
            throw new H2MinutesStudyValidationException("R08 kapsamındaki dört sezondan birini seçin.");
        var snapshot = await (from r in db.H2PerformanceRuns
            join p in db.H2FoulRuns on r.SourceRunId equals p.Id
            join d in db.H2DeviationRuns on p.SourceRunId equals d.Id
            join t in db.H2TrendAnalysisRuns on d.SourceRunId equals t.Id
            where r.Id == id && r.Status == "completed"
            select (Guid?)t.SourceRunId).SingleOrDefaultAsync(ct);
        return snapshot ?? throw new KeyNotFoundException();
    }

    private async Task<Dictionary<(long, long), int?>> Actuals(Guid snapshotId, long[] games, CancellationToken ct)
    {
        var packets = await (from g in db.H2SnapshotGames join t in db.H2SnapshotTargets on g.TargetHash equals t.Hash
            where g.RunId == snapshotId && games.Contains(g.GameId) select new { g.GameId, t.Hash, t.Payload }).ToListAsync(ct);
        var result = new Dictionary<(long, long), int?>();
        foreach (var p in packets)
        {
            if (H2SnapshotService.Hash(p.Payload) != p.Hash) throw new InvalidDataException("Gerçekleşen H2 arşivi doğrulanamadı.");
            using var json = JsonDocument.Parse(p.Payload);
            foreach (var row in json.RootElement.EnumerateArray())
                result.Add((p.GameId, row.GetProperty("playerId").GetInt64()), row.GetProperty("h2Seconds").Deserialize<int?>());
        }
        return result;
    }
}

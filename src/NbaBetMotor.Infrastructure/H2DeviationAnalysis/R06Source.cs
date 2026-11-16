using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.H2MinutesSnapshots;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using NbaBetMotor.Infrastructure.H2TrendAnalysis;

namespace NbaBetMotor.Infrastructure.H2DeviationAnalysis;

internal static class R06Source
{
    // R05's frozen season archive already validates the eligible rosters and the R03 outcomes.
    // Q1/Q2 and the halftime scoreboard come from the same R03 content addresses.
    internal static async Task<List<R06Input>> ReadAsync(NbaDbContext db, Guid snapshotId, R04Game[] games,
        R05PlayerRow[] baseline, CancellationToken ct)
        => await ReadAsync(db, snapshotId, games, baseline, (game, player, baselineRow, detail, margin, role) =>
        {
            var half = detail.GetProperty("halftime");
            return new R06Input(game.GameId, game.GameDate, game.SeasonEndYear, game.IsScored, player.TeamSeasonId,
                player.PlayerId, player.IsStarter, role, player.H1Seconds, Quarter(half, "q1"), Quarter(half, "q2"),
                margin, baselineRow?.BlendedSeconds, player.H2Seconds, player.PlayerName);
        }, ct);

    internal static async Task<List<T>> ReadAsync<T>(NbaDbContext db, Guid snapshotId, R04Game[] games,
        R05PlayerRow[] baseline, Func<R04Game, R04SourcePlayer, R05PlayerRow?, JsonElement, int?, string, T> project,
        CancellationToken ct)
    {
        var predictions = baseline.ToDictionary(r => (r.GameId, r.PlayerId));
        var result = new List<T>();
        foreach (var batch in games.Chunk(32))
        {
            var ids = batch.Select(g => g.GameId).ToArray();
            var sources = await (from game in db.H2SnapshotGames.AsNoTracking()
                join input in db.H2SnapshotInputs on game.InputHash equals input.Hash
                where game.RunId == snapshotId && ids.Contains(game.GameId)
                select new { game.GameId, input.Payload, input.Hash }).ToDictionaryAsync(r => r.GameId, ct);
            foreach (var game in batch)
            {
                if (!sources.TryGetValue(game.GameId, out var source) || H2SnapshotService.Hash(source.Payload) != source.Hash)
                    throw InvalidSource(game.GameId);
                using var raw = JsonDocument.Parse(source.Payload);
                var root = raw.RootElement;
                if (root.GetProperty("gameId").GetInt64() != game.GameId || root.GetProperty("gameDate").Deserialize<DateOnly>() != game.GameDate
                    || root.GetProperty("seasonEndYear").GetInt32() != game.SeasonEndYear
                    || root.GetProperty("eligibleRosterVersion").GetString() != H2SnapshotReport.CurrentRoster)
                    throw InvalidSource(game.GameId);
                var margins = root.GetProperty("teamScores").EnumerateArray()
                    .ToDictionary(s => s.GetProperty("teamSeasonId").GetInt64(), s => s.GetProperty("scoreDifference").Deserialize<int?>());
                var details = root.GetProperty("players").EnumerateArray().ToDictionary(p => p.GetProperty("playerId").GetInt64(),
                    p => p.GetProperty("input"));
                if (details.Count != game.Players.Length) throw InvalidSource(game.GameId);
                foreach (var player in game.Players)
                {
                    if (!details.TryGetValue(player.PlayerId, out var detail) || detail.GetProperty("halftime").GetProperty("teamSeasonId").GetInt64() != player.TeamSeasonId)
                        throw InvalidSource(game.GameId);
                    var hasBaseline = predictions.Remove((game.GameId, player.PlayerId), out var forecast);
                    if (hasBaseline != game.IsScored || forecast != null && (forecast.TeamSeasonId != player.TeamSeasonId
                        || forecast.H1Seconds != player.H1Seconds || forecast.IsStarter != player.IsStarter))
                        throw InvalidSource(game.GameId);
                    var rank = player.Positions.Select(p => (int?)p.Rank).Min();
                    var role = rank switch { 1 => "first", 2 => "second", null => "unranked", _ => "other" };
                    if (forecast != null && forecast.Role != role) throw InvalidSource(game.GameId);
                    result.Add(project(game, player, forecast, detail, margins.GetValueOrDefault(player.TeamSeasonId), role));
                }
            }
        }
        if (predictions.Count > 0) throw new InvalidDataException("R05 tahmin listesinde R03 kadrosuna ait olmayan oyuncular var.");
        return result;
    }

    internal static int? Quarter(JsonElement half, string name, string stat = "secondsPlayed")
    {
        var period = half.GetProperty(name);
        return period.ValueKind == JsonValueKind.Null ? null : period.GetProperty("stats").GetProperty(stat).Deserialize<int?>();
    }

    private static InvalidDataException InvalidSource(long gameId) => new($"R06 için R03 ve R05 kaynakları uyuşmuyor (maç #{gameId}).");
}

using System.Text.Json;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.H2DeviationAnalysis;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using NbaBetMotor.Infrastructure.H2TrendAnalysis;

namespace NbaBetMotor.Infrastructure.H2FoulAnalysis;

internal static class R07Source
{
    public static async Task<List<R07Input>> ReadAsync(NbaDbContext db, Guid snapshotId, R04Game[] games,
        R05PlayerRow[] baseline, R06Forecast[] reference, CancellationToken ct)
    {
        var referenceRows = reference.ToDictionary(r => (r.GameId, r.PlayerId));
        var result = await R06Source.ReadAsync(db, snapshotId, games, baseline, (game, player, r05, detail, margin, role) =>
        {
            var half = detail.GetProperty("halftime");
            var row = PlayerInput(game, player, r05, half, margin, role);
            if (game.IsScored && (!referenceRows.Remove((game.GameId, player.PlayerId), out var r06)
                || r06.TeamSeasonId != player.TeamSeasonId || r06.SeasonEndYear != game.SeasonEndYear || r06.GameDate != game.GameDate
                || r06.R05Seconds != r05?.BlendedSeconds || r06.Role != role || r06.Margin != margin
                || r06.H1Seconds != player.H1Seconds || r06.Q1Seconds != row.Q1Seconds || r06.Q2Seconds != row.Q2Seconds))
                throw new InvalidDataException($"R06 ile R07 devre girdileri uyuşmuyor (maç #{game.GameId}).");
            return row;
        }, ct);
        if (referenceRows.Count != 0) throw new InvalidDataException("R06 arşivinde aday kadroyla eşleşmeyen oyuncu-maç var.");
        return result;
    }

    internal static R07Input PlayerInput(R04Game game, R04SourcePlayer player, R05PlayerRow? r05, JsonElement half,
        int? margin, string role)
    {
        // The warm-up dates use the same depth-chart rule as the scored rows' archived context.
        var primary = R04Analyzer.PrimaryPosition(player);
        var context = r05?.Context ?? R05Analyzer.RosterContext(game, player.TeamSeasonId, primary?.PositionCode, primary?.Rank).Context;
        return new(game.GameId, game.GameDate, game.SeasonEndYear, game.IsScored, player.TeamSeasonId,
            player.PlayerId, player.IsStarter, role, player.H1Seconds, R06Source.Quarter(half, "q1"), R06Source.Quarter(half, "q2"),
            margin, r05?.BlendedSeconds, player.H2Seconds, player.PlayerName, R06Source.Quarter(half, "q1", "pf"),
            R06Source.Quarter(half, "q2", "pf"), half.GetProperty("h1").GetProperty("pf").Deserialize<int?>(), context);
    }
}

using System.Text.Json;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.H2DeviationAnalysis;
using NbaBetMotor.Infrastructure.H2FoulAnalysis;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using NbaBetMotor.Infrastructure.H2TrendAnalysis;

namespace NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

internal static class R08Source
{
    public static async Task<List<R08Input>> ReadAsync(NbaDbContext db, Guid snapshotId, R04Game[] games,
        R05PlayerRow[] baseline, R07Forecast[] previous, CancellationToken ct)
    {
        var reference = previous.ToDictionary(p => (p.GameId, p.PlayerId));
        var rows = await R06Source.ReadAsync(db, snapshotId, games, baseline, (game, player, r05, detail, margin, role) =>
        {
            var half = detail.GetProperty("halftime");
            var stats = half.GetProperty("h1");
            var row = R07Source.PlayerInput(game, player, r05, half, margin, role);
            if (game.IsScored && (!reference.Remove((game.GameId, player.PlayerId), out var f) ||
                f.TeamSeasonId != row.TeamSeasonId || f.GameDate != game.GameDate || f.SeasonEndYear != row.SeasonEndYear ||
                f.Role != role || f.Context != row.Context || f.H1Seconds != row.H1Seconds || f.Margin != margin ||
                f.H1Pf != row.H1Pf || f.Q1Pf != row.Q1Pf || f.Q2Pf != row.Q2Pf || f.R05Seconds != row.R05Seconds))
                throw new InvalidDataException($"R08 ve R07 girdileri uyuşmuyor (maç #{game.GameId}).");
            var observed = R08Engine.MetricKeys.Select(k => stats.GetProperty(k).Deserialize<int?>()).ToArray();
            var card = detail.GetProperty("card");
            var windows = card.GetProperty("windows").EnumerateArray().Select(ReadWindow).ToArray();
            if (card.GetProperty("asOfDateExclusive").Deserialize<DateOnly>() != game.GameDate ||
                !windows.Select(w => w.Size).SequenceEqual(new[]{0, 5, 10, 20}))
                throw new InvalidDataException($"R08 kart tarihi veya penceresi uyuşmuyor (maç #{game.GameId}).");
            return new R08Input(row, observed, windows);
        }, ct);
        if (reference.Count > 0) throw new InvalidDataException("R07 arşivinde kadroyla eşleşmeyen oyuncu-maç var.");
        return rows;
    }

    private static R08CardWindow ReadWindow(JsonElement window)
    {
        var h1 = window.GetProperty("h1");
        var stats = h1.GetProperty("stats");
        var counts = new int?[R08Engine.MetricKeys.Count];
        var means = new double?[counts.Length];
        for (var i = 0; i < counts.Length; i++)
        {
            if (!stats.TryGetProperty(R08Engine.MetricKeys[i], out var metric)) continue;
            counts[i] = metric.GetProperty("validGames").GetInt32();
            means[i] = metric.GetProperty("perGame").Deserialize<double?>();
        }
        return new(window.GetProperty("size").GetInt32(), window.GetProperty("gamesPlayed").GetInt32(),
            h1.GetProperty("secondsPerGame").Deserialize<double?>(), h1.GetProperty("validGames").GetInt32(), counts, means);
    }
}

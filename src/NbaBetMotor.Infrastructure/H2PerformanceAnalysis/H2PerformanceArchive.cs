using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;

namespace NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

internal static class H2PerformanceArchive
{
    internal static H2PerformanceGame Pack(Guid runId, IGrouping<long, R08Forecast> game)
    {
        var rows = game.ToArray();
        var first = rows[0];
        using var buffer = new MemoryStream();
        using (var stream = new BrotliStream(buffer, CompressionLevel.Fastest, true))
            JsonSerializer.Serialize(stream, rows, H2RoleArchive.Json);
        var bytes = buffer.ToArray();
        var index = rows.Select(r => new { r.PlayerId, r.PlayerName, r.TeamSeasonId, r.Group, r.H1Seconds, r.CombinedSeconds });
        return new() { RunId = runId, GameId = game.Key, GameDate = first.GameDate, SeasonEndYear = first.SeasonEndYear,
            Forecasts = bytes, ForecastHash = Hash(bytes), PlayerIndex = JsonSerializer.Serialize(index, H2RoleArchive.Json) };
    }

    internal static R08Forecast[] Unpack(H2PerformanceGame game)
    {
        if (Hash(game.Forecasts) != game.ForecastHash) throw new InvalidDataException("R08 maç tahminleri arşivle uyuşmuyor.");
        using var input = new MemoryStream(game.Forecasts, false);
        using var stream = new BrotliStream(input, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<R08Forecast[]>(stream, H2RoleArchive.Json) ?? throw new InvalidDataException("R08 arşivi okunamadı.");
    }

    internal static string SeasonHash(IEnumerable<H2PerformanceGame> games) =>
        Hash(Encoding.UTF8.GetBytes(string.Join("\n", games.OrderBy(g => g.GameId).Select(g => $"{g.GameId}:{g.ForecastHash}"))));

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}

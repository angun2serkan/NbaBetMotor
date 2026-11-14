using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;

namespace NbaBetMotor.Infrastructure.H2DeviationAnalysis;

internal static class H2DeviationArchive
{
    internal static H2DeviationSeason Pack(Guid runId, int year, R06Forecast[] forecasts)
    {
        using var bytes = new MemoryStream();
        using (var stream = new BrotliStream(bytes, CompressionLevel.Fastest, true))
            JsonSerializer.Serialize(stream, forecasts, H2RoleArchive.Json);
        var payload = bytes.ToArray();
        return new() { RunId = runId, SeasonEndYear = year, Forecasts = payload, ForecastHash = Hash(payload) };
    }

    internal static R06Forecast[] Unpack(H2DeviationSeason season)
    {
        if (Hash(season.Forecasts) != season.ForecastHash) throw new InvalidDataException("R06 tahmin arşivinin içerik özeti uyuşmuyor.");
        using var bytes = new MemoryStream(season.Forecasts, false);
        using var input = new BrotliStream(bytes, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<R06Forecast[]>(input, H2RoleArchive.Json) ?? throw new InvalidDataException("R06 tahminleri okunamadı.");
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}

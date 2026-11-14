using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;

namespace NbaBetMotor.Infrastructure.H2TrendAnalysis;

internal sealed record R05SeasonView(R04Game[] Games, ILookup<long, R05PlayerRow> Forecasts, Lazy<R05Analyzer> Analyzer);

public sealed class H2TrendArchive
{
    private readonly SemaphoreSlim gate = new(1);
    private (Guid RunId, int Year) cachedKey;
    private R05SeasonView? cached;

    internal static (byte[] Bytes, string Hash) Pack(IReadOnlyList<R05PlayerRow> rows)
    {
        using var buffer = new MemoryStream();
        using (var stream = new BrotliStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            JsonSerializer.Serialize(stream, rows, H2RoleArchive.Json);
        var bytes = buffer.ToArray();
        return (bytes, Digest(bytes));
    }

    internal static R05PlayerRow[] Unpack(H2TrendAnalysisSeason season)
    {
        if (Digest(season.Forecasts) != season.ForecastHash) throw new InvalidDataException("R05 tahmin arşivi doğrulanamadı.");
        using var buffer = new MemoryStream(season.Forecasts, writable: false);
        using var stream = new BrotliStream(buffer, CompressionMode.Decompress);
        return JsonSerializer.Deserialize<R05PlayerRow[]>(stream, H2RoleArchive.Json)
            ?? throw new InvalidDataException("R05 tahmin satırları okunamadı.");
    }

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    internal static async Task<R04SeasonArchive> ReadSourceAsync(NbaDbContext db, Guid sourceRunId, int year, string hash, CancellationToken ct)
    {
        var data = await db.H2RoleSeasonData.AsNoTracking().SingleAsync(s => s.Hash == hash, ct);
        if (data.SourceRunId != sourceRunId || data.SeasonEndYear != year)
            throw new InvalidDataException("R05 kaynak sezonu veya yayın kimliği uyuşmuyor.");
        return H2RoleArchive.Unpack(data);
    }

    internal static Dictionary<long, string?> LastTeamNames(R04Game[] games)
    {
        var result = new Dictionary<long, string?>();
        foreach (var game in games.OrderBy(g => g.GameDate).ThenBy(g => g.GameId))
            foreach (var player in game.Players)
                result[player.PlayerId] = player.TeamSeasonId == game.HomeTeamSeasonId ? game.HomeTeam : game.AwayTeam;
        return result;
    }

    internal async Task<R05SeasonView> ReadAsync(NbaDbContext db, H2TrendAnalysisRun run, int year, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var key = (run.Id, year);
            if (cachedKey == key && cached != null) return cached;
            var season = await db.H2TrendAnalysisSeasons.AsNoTracking()
                .SingleAsync(s => s.RunId == run.Id && s.SeasonEndYear == year, ct);
            var source = await ReadSourceAsync(db, run.SourceRunId, year, season.DataHash, ct);
            var previousHash = await db.H2TrendAnalysisSeasons.Where(s => s.RunId == run.Id && s.SeasonEndYear == year - 1)
                .Select(s => s.DataHash).SingleOrDefaultAsync(ct);
            var previousTeams = previousHash == null ? null
                : LastTeamNames((await ReadSourceAsync(db, run.SourceRunId, year - 1, previousHash, ct)).Games);
            var analyzer = new Lazy<R05Analyzer>(() => new R05Analyzer(source.Games, run.ToleranceSeconds, run.MinGames, run.PeerWeight, previousTeams));
            cached = new(source.Games, Unpack(season).ToLookup(row => row.GameId), analyzer);
            cachedKey = key;
            return cached;
        }
        finally { gate.Release(); }
    }
}

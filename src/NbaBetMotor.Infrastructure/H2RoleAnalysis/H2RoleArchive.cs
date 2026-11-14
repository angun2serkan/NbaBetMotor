using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.H2RoleAnalysis;

internal sealed record R04SeasonArchive(Guid SourceRunId, int SeasonEndYear, string Version, R04Game[] Games);
internal sealed record R04SeasonView(R04Game[] Games, R04Analyzer Analyzer);

public sealed class H2RoleArchive
{
    internal const string Version = "r04-season-v1";
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim gate = new(1);
    private (string Hash, int Tolerance, int Minimum) cachedKey;
    private R04SeasonView? cached;

    internal static H2RoleSeasonData Pack(R04SeasonArchive season)
    {
        using var buffer = new MemoryStream();
        using (var stream = new BrotliStream(buffer, CompressionLevel.Fastest, leaveOpen: true))
            JsonSerializer.Serialize(stream, season, Json);
        var bytes = buffer.ToArray();
        return new()
        {
            SourceRunId = season.SourceRunId,
            SeasonEndYear = season.SeasonEndYear,
            Version = Version,
            Hash = Digest(bytes),
            CompressedGames = bytes
        };
    }

    internal static R04SeasonArchive Unpack(H2RoleSeasonData row)
    {
        if (Digest(row.CompressedGames) != row.Hash) throw new InvalidDataException("R04 sezon kaydı doğrulanamadı.");
        using var buffer = new MemoryStream(row.CompressedGames, writable: false);
        using var stream = new BrotliStream(buffer, CompressionMode.Decompress);
        var season = JsonSerializer.Deserialize<R04SeasonArchive>(stream, Json);
        if (season == null || season.SourceRunId != row.SourceRunId || season.SeasonEndYear != row.SeasonEndYear || season.Version != Version)
            throw new InvalidDataException("R04 sezon kaydının sürümü veya kaynağı uyuşmuyor.");
        return season;
    }

    // The R04 and R05 workers may request the same immutable input archive concurrently.
    internal static async Task<(string Hash, R04SeasonArchive Season)> GetOrCreateSeasonAsync(
        NbaDbContext db, R04Source source, int year, CancellationToken ct)
    {
        var query = db.H2RoleSeasonData.AsNoTracking().Where(s =>
            s.SourceRunId == source.Report.Id && s.Version == Version && s.SeasonEndYear == year);
        var existing = await query.SingleOrDefaultAsync(ct);
        if (existing != null) return (existing.Hash, Unpack(existing));

        var games = new List<R04Game>();
        await foreach (var game in source.ReadSeasonAsync(year, ct)) games.Add(game);
        var season = new R04SeasonArchive(source.Report.Id, year, Version, games.ToArray());
        var data = Pack(season);
        var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ml.h2_role_season_data (hash, source_run_id, season_end_year, version, compressed_games)
            VALUES ({data.Hash}, {data.SourceRunId}, {year}, {Version}, {data.CompressedGames})
            ON CONFLICT (source_run_id, season_end_year, version) DO NOTHING
            """, ct);
        if (inserted == 1) return (data.Hash, season);
        existing = await query.SingleAsync(ct);
        return (existing.Hash, Unpack(existing));
    }

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    // Only the most recently inspected season stays resident. A request for a different setting gets its own analyzer.
    internal async Task<R04SeasonView> ReadAsync(NbaDbContext db, H2RoleAnalysisRun run, int year, CancellationToken ct)
    {
        var hash = await db.H2RoleAnalysisSeasons.Where(s => s.RunId == run.Id && s.SeasonEndYear == year)
            .Select(s => s.DataHash).SingleAsync(ct);
        var key = (hash, run.ToleranceSeconds, run.MinGames);
        await gate.WaitAsync(ct);
        try
        {
            if (cached != null && cachedKey == key) return cached;
            var record = await db.H2RoleSeasonData.SingleAsync(s => s.Hash == hash, ct);
            var season = Unpack(record);
            if (season.SourceRunId != run.SourceRunId || season.SeasonEndYear != year)
                throw new InvalidDataException("Analiz kayıtları seçilen sezona ait değil.");
            var view = new R04SeasonView(season.Games, new R04Analyzer(season.Games, run.ToleranceSeconds, run.MinGames));
            cached = view;
            cachedKey = key;
            return view;
        }
        finally { gate.Release(); }
    }
}

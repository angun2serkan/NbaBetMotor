using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2MinutesSnapshots;

public sealed class H2SnapshotService(NbaDbContext db, TimeProvider clock) : IH2SnapshotService
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    internal static string Encode<T>(T value) => JsonSerializer.Serialize(value, Json);

    public async Task<H2SnapshotJob> StartAsync(H2SnapshotRequest request, CancellationToken ct)
    {
        var key = request.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 160 || key.Contains('\0') ||
            request.Scope is not ("single_game" or "four_seasons") ||
            ((request.Scope == "single_game") != request.GameId.HasValue) || request.GameId is <= 0)
            throw new H2MinutesStudyValidationException("Geçerli kapsam, maç ve istek kimliği gereklidir.");
        var existing = await db.H2SnapshotRuns.SingleOrDefaultAsync(x => x.IdempotencyKey == key, ct);
        if (existing is not null) return await SameRequest(existing, request, ct);
        if (request.GameId.HasValue && !await (from g in db.Games join s in db.Seasons on g.SeasonId equals s.SeasonId
            where g.GameId == request.GameId && g.CountsTowardRegularSeason && s.EndYear >= 2023 && s.EndYear <= 2026 select g.GameId).AnyAsync(ct))
            throw new H2MinutesStudyValidationException("Maç seçilen dört normal sezonun kapsamında bulunamadı.");
        var now = clock.GetUtcNow();
        var title = request.GameId is { } game ? $"R03 · Maç #{game} · Devre kayıtları" : "R03 · Dört sezon · Devre kayıtları";
        var row = new H2SnapshotRun { Id = Guid.NewGuid(), CreatedAt = now, IdempotencyKey = key, Scope = request.Scope,
            GameId = request.GameId, Title = $"{title} · Çeyrek kadrosu · {now:yyyy-MM-dd HH:mm} UTC" };
        db.H2SnapshotRuns.Add(row);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(row).State = EntityState.Detached;
            return await SameRequest(await db.H2SnapshotRuns.SingleAsync(x => x.IdempotencyKey == key, ct), request, ct);
        }
        return await Job(row, ct);
    }

    private Task<H2SnapshotJob> SameRequest(H2SnapshotRun row, H2SnapshotRequest request, CancellationToken ct) =>
        row.GameId == request.GameId && row.Scope == request.Scope ? Job(row, ct)
        : throw new H2MinutesStudyConflictException("Bu istek kimliği farklı bir kapsama ait.");

    public async Task<H2SnapshotJob> GetAsync(Guid id, CancellationToken ct) =>
        await Job(await db.H2SnapshotRuns.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw new KeyNotFoundException(), ct);

    public async Task<H2SnapshotJob> LatestAsync(CancellationToken ct) =>
        await Job(await db.H2SnapshotRuns.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException(), ct);

    private async Task<H2SnapshotJob> Job(H2SnapshotRun r, CancellationToken ct)
    {
        var report = ParseReport(r.ReportJson);
        var stage = r.Status == "running" ? await db.H2SnapshotGames.AnyAsync(g => g.RunId == r.Id, ct) ? "targets" : "inputs" : r.Status;
        return new(r.Id, r.Title, r.Scope, r.GameId, r.Status, r.CreatedAt, r.CompletedAt, r.Error, r.ProcessedGames, r.TotalGames, stage, report?.Id, report);
    }

    public async Task<H2SnapshotJob> CancelAsync(Guid id, CancellationToken ct)
    {
        await db.H2SnapshotRuns.Where(x => x.Id == id && (x.Status == "queued" || x.Status == "running"))
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, "cancelled").SetProperty(x => x.CompletedAt, clock.GetUtcNow()), ct);
        return await GetAsync(id, ct);
    }

    private static H2SnapshotReport? ParseReport(string? json) => json is null ? null : JsonSerializer.Deserialize<H2SnapshotReport>(json, Json);
    public async Task<H2SnapshotReport?> FindReportAsync(Guid id, CancellationToken ct) => ParseReport(
        await db.H2SnapshotRuns.Where(x => x.Id == id && x.Status == "completed").Select(x => x.ReportJson).SingleOrDefaultAsync(ct));

    private async Task RequirePublished(Guid id, CancellationToken ct)
    {
        var status = await db.H2SnapshotRuns.Where(x => x.Id == id).Select(x => x.Status).SingleOrDefaultAsync(ct)
            ?? throw new KeyNotFoundException();
        if (status != "completed") throw new H2MinutesStudyConflictException("Kapsam, çalışma tamamlandığında açılır.");
    }

    internal static H2SnapshotMatch Match(H2SnapshotGame g) => new(g.GameId, g.SeasonEndYear, g.GameDate, g.HomeTeam, g.AwayTeam,
        g.ExclusionReason != null ? "excluded" : g.GameDate < H2MinutesStudyProtocol.Current.ScoredFromDate ? "history_only" : "included",
        g.ExclusionReason, g.PlayerCount, g.ZeroH1Count, g.ValidTargetCount, g.InputHash, g.TargetHash);

    public async Task<H2MinutesPage<H2SnapshotMatch>> GamesAsync(Guid id, int? seasonEndYear, int page, int pageSize, CancellationToken ct)
    {
        if (page is < 1 or > 1000000 || pageSize is < 1 or > 100 || (seasonEndYear.HasValue && !H2MinutesStudyProtocol.Current.SeasonEndYears.Contains(seasonEndYear.Value)))
            throw new H2MinutesStudyValidationException("Geçerli sezon, sayfa ve sayfa boyutu seçin.");
        await RequirePublished(id, ct);
        var query = db.H2SnapshotGames.Where(g => g.RunId == id && (!seasonEndYear.HasValue || g.SeasonEndYear == seasonEndYear));
        var total = await query.CountAsync(ct);
        var rows = await query.OrderBy(g => g.GameDate).ThenBy(g => g.GameId).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(g => new H2SnapshotGame { GameId = g.GameId, GameDate = g.GameDate, SeasonEndYear = g.SeasonEndYear, HomeTeam = g.HomeTeam,
                AwayTeam = g.AwayTeam, ExclusionReason = g.ExclusionReason, InputHash = g.InputHash, TargetHash = g.TargetHash,
                PlayerCount = g.PlayerCount, ValidTargetCount = g.ValidTargetCount, ZeroH1Count = g.ZeroH1Count }).ToArrayAsync(ct);
        return new(rows.Select(Match).ToArray(), page, pageSize, total);
    }

    public async Task<JsonElement> DetailAsync(Guid id, long gameId, long? playerId, CancellationToken ct)
    {
        await RequirePublished(id, ct);
        var row = await db.H2SnapshotGames.SingleOrDefaultAsync(g => g.RunId == id && g.GameId == gameId, ct) ?? throw new KeyNotFoundException();
        var game = Match(row);
        var coverage = JsonSerializer.Deserialize<JsonElement>(row.CoverageJson);
        if (row.InputHash == null)
        {
            if (playerId.HasValue) throw new KeyNotFoundException();
            return JsonSerializer.SerializeToElement(new { game, coverage, players = Array.Empty<object>(), depthCharts = Array.Empty<object>(), unlistedRoster = Array.Empty<object>() }, Json);
        }
        var inputs = Verified(await db.H2SnapshotInputs.Where(x => x.Hash == row.InputHash).Select(x => x.Payload).SingleAsync(ct), row.InputHash);
        var targets = Verified(await db.H2SnapshotTargets.Where(x => x.Hash == row.TargetHash).Select(x => x.Payload).SingleAsync(ct), row.TargetHash!);
        var labels = targets.EnumerateArray().ToDictionary(p => p.GetProperty("playerId").GetInt64());
        var players = inputs.GetProperty("players").EnumerateArray();
        if (playerId.HasValue)
        {
            var p = players.SingleOrDefault(x => x.GetProperty("playerId").GetInt64() == playerId);
            if (p.ValueKind == JsonValueKind.Undefined) throw new KeyNotFoundException();
            return JsonSerializer.SerializeToElement(new { playerId, playerName = p.GetProperty("playerName"), teamSeasonId = p.GetProperty("teamSeasonId"),
                h1Seconds = p.GetProperty("h1Seconds"), input = p.GetProperty("input"), inputHash = p.GetProperty("inputHash"), target = labels[playerId.Value] }, Json);
        }
        var summaries = players.Select(p => new { playerId = p.GetProperty("playerId"), playerName = p.GetProperty("playerName"),
            teamSeasonId = p.GetProperty("teamSeasonId"), h1Seconds = p.GetProperty("h1Seconds"), h2Seconds = labels[p.GetProperty("playerId").GetInt64()].GetProperty("h2Seconds"),
            cardSource = p.GetProperty("input").GetProperty("card").GetProperty("source"), depthPositions = p.GetProperty("input").GetProperty("depthPositions") });
        return JsonSerializer.SerializeToElement(new { game, players = summaries, depthCharts = inputs.GetProperty("depthCharts"),
            quarterSources = inputs.TryGetProperty("quarterSources", out var quarterSources) ? quarterSources : (JsonElement?)null,
            unlistedRoster = coverage.GetProperty("unlistedRoster"), coverage }, Json);
    }

    internal static JsonElement Verified(string text, string hash) => Hash(text) == hash ? JsonSerializer.Deserialize<JsonElement>(text)
        : throw new H2MinutesStudyConflictException("Arşiv kaydının içerik doğrulaması başarısız.");
}

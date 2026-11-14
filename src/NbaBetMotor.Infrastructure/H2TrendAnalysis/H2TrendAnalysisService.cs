using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2TrendAnalysis;

public sealed class H2TrendAnalysisService(NbaDbContext db, H2TrendArchive archive, TimeProvider clock) : IH2TrendAnalysisService
{
    public async Task<H2TrendJob> StartAsync(H2TrendRequest request, CancellationToken ct)
    {
        var key = request.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 160 || key.Contains('\0') ||
            request.ToleranceSeconds is < 0 or > 1440 || request.MinGames is < 1 or > 82 || request.PeerWeight is < 1 or > 82)
            throw new H2MinutesStudyValidationException("H1 aralığı 0–1440 saniye, asgari örnek ve rol ağırlığı 1–82 maç olmalı ve istek kimliği belirtilmelidir.");
        var existing = await db.H2TrendAnalysisRuns.SingleOrDefaultAsync(r => r.IdempotencyKey == key, ct);
        if (existing != null) return await SameRequest(existing, request, ct);

        var source = await db.H2SnapshotRuns.Where(r => r.Scope == "four_seasons" && r.Status == "completed")
            .OrderByDescending(r => r.CompletedAt).ThenByDescending(r => r.Id).Select(r => new { r.Id, r.ReportJson }).FirstOrDefaultAsync(ct)
            ?? throw new H2MinutesStudyConflictException("Önce R03’te dört sezonluk devre kayıtlarını tamamlayın.");
        var sourceReport = JsonSerializer.Deserialize<H2SnapshotReport>(source.ReportJson ?? "null", H2RoleArchive.Json);
        if (sourceReport?.EligibleRosterVersion != H2SnapshotReport.CurrentRoster)
            throw new H2MinutesStudyConflictException("En son dört sezonluk R03 kaydı eski kadro kaynağını kullanıyor. Önce R03 bölümünden çeyrek kadrolarıyla dört sezon kaydı oluşturun.");
        var now = clock.GetUtcNow();
        var minutes = (request.ToleranceSeconds / 60m).ToString("0.##", CultureInfo.GetCultureInfo("tr-TR"));
        var run = new H2TrendAnalysisRun
        {
            Id = Guid.NewGuid(),
            SourceRunId = source.Id,
            CreatedAt = now,
            Title = $"R05 · Süre trendi ve kadro · ±{minutes} dk · en az {request.MinGames} maç · rol ağırlığı {request.PeerWeight} · {now:yyyy-MM-dd HH:mm} UTC",
            IdempotencyKey = key,
            MinGames = request.MinGames,
            PeerWeight = request.PeerWeight,
            ToleranceSeconds = request.ToleranceSeconds
        };
        db.Add(run);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.Entry(run).State = EntityState.Detached;
            return await SameRequest(await db.H2TrendAnalysisRuns.SingleAsync(r => r.IdempotencyKey == key, ct), request, ct);
        }
        return await Job(run, ct);
    }

    private Task<H2TrendJob> SameRequest(H2TrendAnalysisRun r, H2TrendRequest request, CancellationToken ct) =>
        r.PeerWeight == request.PeerWeight && r.MinGames == request.MinGames && r.ToleranceSeconds == request.ToleranceSeconds ? Job(r, ct)
        : throw new H2MinutesStudyConflictException("İstek kimliği farklı R05 ayarları için kullanılmış.");

    private async Task<H2TrendJob> Job(H2TrendAnalysisRun r, CancellationToken ct)
    {
        var seasons = await db.H2TrendAnalysisSeasons.CountAsync(s => s.RunId == r.Id && s.SummaryJson != null, ct);
        var report = Parse(r.ReportJson);
        return new(r.Id, r.Title, r.SourceRunId, r.Status, r.CreatedAt, r.CompletedAt, r.Error, seasons, r.ToleranceSeconds, r.MinGames, r.PeerWeight, report?.Id, report);
    }

    private static H2TrendReport? Parse(string? payload) => payload == null ? null : JsonSerializer.Deserialize<H2TrendReport>(payload, H2RoleArchive.Json);

    public async Task<H2TrendJob> LatestAsync(CancellationToken ct) => await Job(
        await db.H2TrendAnalysisRuns.OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct) ?? throw new KeyNotFoundException(), ct);
    public async Task<H2TrendJob> GetAsync(Guid id, CancellationToken ct) => await Job(await Run(id, ct), ct);
    private async Task<H2TrendAnalysisRun> Run(Guid id, CancellationToken ct) =>
        await db.H2TrendAnalysisRuns.SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new KeyNotFoundException();

    public async Task<H2TrendJob> CancelAsync(Guid id, CancellationToken ct)
    {
        await db.H2TrendAnalysisRuns.Where(r => r.Id == id && (r.Status == "queued" || r.Status == "running"))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "cancelled").SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
        return await GetAsync(id, ct);
    }
    public async Task<H2TrendReport?> FindReportAsync(Guid id, CancellationToken ct) => Parse(
        await db.H2TrendAnalysisRuns.Where(r => r.Id == id && r.Status == "completed").Select(r => r.ReportJson).SingleOrDefaultAsync(ct));

    private async Task<H2TrendAnalysisRun> Published(Guid id, CancellationToken ct)
    {
        var r = await Run(id, ct);
        if (r.Status != "completed") throw new H2MinutesStudyConflictException("Analiz tamamlandığında maç ve oyuncu detayları açılır.");
        return r;
    }
    private async Task<R05SeasonView> Season(Guid id, int year, CancellationToken ct)
    {
        if (!H2MinutesStudyProtocol.Current.SeasonEndYears.Contains(year)) throw new H2MinutesStudyValidationException("R05 kapsamındaki sezonlardan birini seçin.");
        return await archive.ReadAsync(db, await Published(id, ct), year, ct);
    }
    public async Task<IReadOnlyList<H2RoleTeam>> TeamsAsync(Guid id, int seasonEndYear, CancellationToken ct)
    {
        var view = await Season(id, seasonEndYear, ct);
        return view.Games.Where(g => g.IsScored).SelectMany(g => new[] { (g.HomeTeamSeasonId, g.HomeTeam), (g.AwayTeamSeasonId, g.AwayTeam) })
            .Where(t => t.Item1.HasValue).Select(t => new H2RoleTeam(t.Item1!.Value, t.Item2)).DistinctBy(t => t.TeamSeasonId)
            .OrderBy(t => t.TeamName, StringComparer.Ordinal).ToArray();
    }

    public async Task<H2MinutesPage<H2RoleMatch>> GamesAsync(Guid id, int seasonEndYear, long? teamSeasonId, int page, int pageSize, CancellationToken ct)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100 || teamSeasonId is <= 0) throw new H2MinutesStudyValidationException("Maç filtresi veya sayfa geçersiz.");
        var view = await Season(id, seasonEndYear, ct);
        var matches = view.Games.Where(g => g.IsScored && (!teamSeasonId.HasValue || g.HomeTeamSeasonId == teamSeasonId || g.AwayTeamSeasonId == teamSeasonId))
            .OrderByDescending(g => g.GameDate).ThenBy(g => g.GameId).ToArray();
        return new(matches.Skip((page - 1) * pageSize).Take(pageSize).Select(g => new H2RoleMatch(g.GameId, g.SeasonEndYear, g.GameDate, g.HomeTeam, g.AwayTeam)).ToArray(),
            page, pageSize, matches.Length);
    }

    public async Task<JsonElement> DetailAsync(Guid id, long gameId, long? playerId, CancellationToken ct)
    {
        var r = await Published(id, ct);
        var year = await db.H2SnapshotGames.Where(g => g.RunId == r.SourceRunId && g.GameId == gameId && g.ExclusionReason == null && g.GameDate >= H2MinutesStudyProtocol.Current.ScoredFromDate)
            .Select(g => (int?)g.SeasonEndYear).SingleOrDefaultAsync(ct) ?? throw new KeyNotFoundException();
        var view = await archive.ReadAsync(db, r, year, ct);
        var game = view.Games.Single(g => g.GameId == gameId);
        var forecasts = view.Forecasts[gameId];
        if (playerId.HasValue)
        {
            var frozen = forecasts.SingleOrDefault(f => f.PlayerId == playerId.Value) ?? throw new KeyNotFoundException();
            var detail = view.Analyzer.Value.Detail(gameId, playerId.Value) with { Player = frozen };
            var obj = JsonSerializer.SerializeToNode(detail, H2RoleArchive.Json)!.AsObject();
            obj["gameId"] = gameId;
            obj["seasonEndYear"] = year;
            return JsonSerializer.SerializeToElement(obj);
        }
        var players = new JsonArray();
        var actuals = game.Players.ToDictionary(p => p.PlayerId, p => p.H2Seconds);
        foreach (var row in forecasts)
        {
            var player = JsonSerializer.SerializeToNode(row, H2RoleArchive.Json)!.AsObject();
            player["actualH2Seconds"] = actuals[row.PlayerId];
            players.Add(player);
        }
        return JsonSerializer.SerializeToElement(new { game.GameId, game.SeasonEndYear, game.GameDate,
            game.HomeTeam, game.AwayTeam, players }, H2RoleArchive.Json);
    }
}

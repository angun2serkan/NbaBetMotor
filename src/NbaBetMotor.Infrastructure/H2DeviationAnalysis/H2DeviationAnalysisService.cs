using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2DeviationAnalysis;

public sealed class H2DeviationAnalysisService(NbaDbContext db, TimeProvider clock) : IH2DeviationAnalysisService
{
    public async Task<H2DeviationJob> StartAsync(H2DeviationRequest request, CancellationToken ct)
    {
        var key = request.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 160 || key.Contains('\0') || request.HistoryWindow is < 2 or > 82
            || request.MinGames < 2 || request.MinGames > request.HistoryWindow)
            throw new H2MinutesStudyValidationException("İstek kimliği, 2–82 maçlık geçmiş ve pencereyi aşmayan en az iki maçlık örnek gerekir.");

        var runs = db.H2DeviationRuns.AsNoTracking();
        var existing = await runs.SingleOrDefaultAsync(r => r.IdempotencyKey == key, ct);
        if (existing != null) return await SameRequest(existing, request, ct);
        var source = await db.H2TrendAnalysisRuns.Where(r => r.Status == "completed" && r.PeerWeight == 5
            && r.ToleranceSeconds == 60 && r.MinGames == 5).OrderByDescending(r => r.CompletedAt).ThenByDescending(r => r.Id)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct)
            ?? throw new H2MinutesStudyConflictException("Önce R05’te ±1 dakika, en az 5 maç ve rol ağırlığı 5 ile dört sezonluk koşuyu tamamlayın.");
        var now = clock.GetUtcNow();
        var settings = $"{request.HistoryWindow} maç · en az {request.MinGames} · {now:yyyy-MM-dd HH:mm} UTC";
        var run = new H2DeviationRun
        {
            Id = Guid.NewGuid(), MarginReportId = Guid.NewGuid(), SourceRunId = source, IdempotencyKey = key,
            MinGames = request.MinGames, HistoryWindow = request.HistoryWindow, CreatedAt = now,
            Title = $"R06 · H1 sapması, Q1/Q2 ve hata yönü · {settings}",
            MarginTitle = $"R06 · Devre skor farkına göre R05 hata yönü · {settings}"
        };
        db.Add(run);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "IX_h2_deviation_runs_idempotency_key" })
        {
            db.Entry(run).State = EntityState.Detached;
            return await SameRequest(await runs.SingleAsync(r => r.IdempotencyKey == key, ct), request, ct);
        }
        return await Job(run, ct);
    }

    private Task<H2DeviationJob> SameRequest(H2DeviationRun row, H2DeviationRequest request, CancellationToken ct) =>
        row.HistoryWindow == request.HistoryWindow && row.MinGames == request.MinGames ? Job(row, ct)
        : throw new H2MinutesStudyConflictException("İstek kimliği farklı R06 ayarları için kullanılmış.");

    private async Task<H2DeviationJob> Job(H2DeviationRun row, CancellationToken ct)
    {
        var count = await db.H2DeviationSeasons.CountAsync(s => s.RunId == row.Id, ct);
        var report = Read(row.ReportJson);
        var margin = Read(row.MarginReportJson);
        return new(row.Id, row.Title, row.SourceRunId, row.Status, row.CreatedAt, row.CompletedAt, row.Error, count,
            row.HistoryWindow, row.MinGames, report?.Id, margin?.Id, report, margin);
    }

    private static H2DeviationReport? Read(string? json) => json == null ? null
        : JsonSerializer.Deserialize<H2DeviationReport>(json, H2RoleArchive.Json) ?? throw new InvalidDataException("R06 raporu okunamadı.");

    public async Task<H2DeviationJob> LatestAsync(CancellationToken ct) => await Job(await db.H2DeviationRuns
        .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct) ?? throw new KeyNotFoundException(), ct);

    public async Task<H2DeviationJob> GetAsync(Guid id, CancellationToken ct) => await Job(await db.H2DeviationRuns
        .SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new KeyNotFoundException(), ct);

    public async Task<H2DeviationJob> CancelAsync(Guid id, CancellationToken ct)
    {
        await db.H2DeviationRuns.Where(r => r.Id == id && (r.Status == "queued" || r.Status == "running"))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "cancelled").SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
        return await GetAsync(id, ct);
    }

    public async Task<H2DeviationReport?> FindReportAsync(Guid id, CancellationToken ct) => Read(await db.H2DeviationRuns
        .Where(r => r.Status == "completed" && (r.Id == id || r.MarginReportId == id))
        .Select(r => r.Id == id ? r.ReportJson : r.MarginReportJson).SingleOrDefaultAsync(ct));
}

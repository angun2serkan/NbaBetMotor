using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

public sealed partial class H2PerformanceAnalysisService(NbaDbContext db, TimeProvider clock) : IH2PerformanceAnalysisService
{
    public async Task<H2PerformanceJob> StartAsync(H2PerformanceRequest request, CancellationToken ct)
    {
        var key = request.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 160 || key.Contains('\0') || request.CardWindow is not ("all" or "season" or "last5" or "last10" or "last20"))
            throw new H2MinutesStudyValidationException("İstek kimliği ve geçerli bir kart penceresi gerekir.");

        var runs = db.H2PerformanceRuns.AsNoTracking();
        var existing = await runs.SingleOrDefaultAsync(r => r.IdempotencyKey == key, ct);
        if (existing != null) return await SameRequest(existing, request, ct);
        var source = await db.H2FoulRuns.Where(r => r.Status == "completed" && r.H1BandMinutes == 2).OrderByDescending(r => r.CompletedAt).ThenByDescending(r => r.Id)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct)
            ?? throw new H2MinutesStudyConflictException("Önce R07’de iki dakikalık H1 aralığıyla dört sezonluk koşuyu tamamlayın.");
        var now = clock.GetUtcNow();
        var period = request.CardWindow switch { "all" => "tüm kart pencereleri", "season" => "sezon içi", _ => "son " + request.CardWindow[4..] + " maç" };
        var title = $"R08 · İlk yarı performansı ve kişisel normal · {period} · {now:yyyy-MM-dd HH:mm} UTC";
        var run = new H2PerformanceRun
        {
            Id = Guid.NewGuid(), SourceRunId = source, IdempotencyKey = key,
            CardWindow = request.CardWindow, CreatedAt = now, Title = title
        };
        db.Add(run);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "IX_h2_performance_runs_idempotency_key" })
        {
            db.Entry(run).State = EntityState.Detached;
            return await SameRequest(await runs.SingleAsync(r => r.IdempotencyKey == key, ct), request, ct);
        }
        return await Job(run, ct);
    }

    private Task<H2PerformanceJob> SameRequest(H2PerformanceRun row, H2PerformanceRequest request, CancellationToken ct) =>
        row.CardWindow == request.CardWindow ? Job(row, ct)
        : throw new H2MinutesStudyConflictException("İstek kimliği farklı R08 ayarları için kullanılmış.");

    private async Task<H2PerformanceJob> Job(H2PerformanceRun row, CancellationToken ct)
    {
        var count = await db.H2PerformanceSeasons.CountAsync(s => s.RunId == row.Id, ct);
        var report = Read(row.ReportJson);
        return new(row.Id, row.Title, row.SourceRunId, row.Status, row.CreatedAt, row.CompletedAt, row.Error, count,
            row.CardWindow, report?.Id, report);
    }

    private static H2PerformanceReport? Read(string? json) => json == null ? null
        : JsonSerializer.Deserialize<H2PerformanceReport>(json, H2RoleArchive.Json) ?? throw new InvalidDataException("R08 raporu okunamadı.");

    public async Task<H2PerformanceJob> LatestAsync(CancellationToken ct) => await Job(await db.H2PerformanceRuns
        .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct) ?? throw new KeyNotFoundException(), ct);

    public async Task<H2PerformanceJob> GetAsync(Guid id, CancellationToken ct) => await Job(await db.H2PerformanceRuns
        .SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new KeyNotFoundException(), ct);

    public async Task<H2PerformanceJob> CancelAsync(Guid id, CancellationToken ct)
    {
        await db.H2PerformanceRuns.Where(r => r.Id == id && (r.Status == "queued" || r.Status == "running"))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "cancelled").SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
        return await GetAsync(id, ct);
    }

    public async Task<H2PerformanceReport?> FindReportAsync(Guid id, CancellationToken ct) => Read(await db.H2PerformanceRuns
        .Where(r => r.Status == "completed" && r.Id == id)
        .Select(r => r.ReportJson).SingleOrDefaultAsync(ct));
}

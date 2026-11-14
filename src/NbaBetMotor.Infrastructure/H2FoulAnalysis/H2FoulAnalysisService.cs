using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2FoulAnalysis;

public sealed class H2FoulAnalysisService(NbaDbContext db, TimeProvider clock) : IH2FoulAnalysisService
{
    public async Task<H2FoulJob> StartAsync(H2FoulRequest request, CancellationToken ct)
    {
        var key = request.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 160 || key.Contains('\0') || request.H1BandMinutes is < 1 or > 6)
            throw new H2MinutesStudyValidationException("İstek kimliği ve 1–6 dakika arasında bir H1 karşılaştırma aralığı gerekir.");

        var runs = db.H2FoulRuns.AsNoTracking();
        var existing = await runs.SingleOrDefaultAsync(r => r.IdempotencyKey == key, ct);
        if (existing != null) return await SameRequest(existing, request, ct);
        var source = await db.H2DeviationRuns.Where(r => r.Status == "completed" && r.HistoryWindow == 10 && r.MinGames == 5).OrderByDescending(r => r.CompletedAt).ThenByDescending(r => r.Id)
            .Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct)
            ?? throw new H2MinutesStudyConflictException("Önce R06’da 10 maçlık geçmiş ve en az 5 maç ayarıyla dört sezonluk koşuyu tamamlayın.");
        var now = clock.GetUtcNow();
        var title = $"R07 · İlk yarı faul yükü ve devre farkı · {request.H1BandMinutes} dk H1 aralığı · {now:yyyy-MM-dd HH:mm} UTC";
        var run = new H2FoulRun
        {
            Id = Guid.NewGuid(), SourceRunId = source, IdempotencyKey = key,
            H1BandMinutes = request.H1BandMinutes, CreatedAt = now, Title = title
        };
        db.Add(run);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: "IX_h2_foul_runs_idempotency_key" })
        {
            db.Entry(run).State = EntityState.Detached;
            return await SameRequest(await runs.SingleAsync(r => r.IdempotencyKey == key, ct), request, ct);
        }
        return await Job(run, ct);
    }

    private Task<H2FoulJob> SameRequest(H2FoulRun row, H2FoulRequest request, CancellationToken ct) =>
        row.H1BandMinutes == request.H1BandMinutes ? Job(row, ct)
        : throw new H2MinutesStudyConflictException("İstek kimliği farklı R07 ayarları için kullanılmış.");

    private async Task<H2FoulJob> Job(H2FoulRun row, CancellationToken ct)
    {
        var count = await db.H2FoulSeasons.CountAsync(s => s.RunId == row.Id, ct);
        var report = Read(row.ReportJson);
        return new(row.Id, row.Title, row.SourceRunId, row.Status, row.CreatedAt, row.CompletedAt, row.Error, count,
            row.H1BandMinutes, report?.Id, report);
    }

    private static H2FoulReport? Read(string? json) => json == null ? null
        : JsonSerializer.Deserialize<H2FoulReport>(json, H2RoleArchive.Json) ?? throw new InvalidDataException("R07 raporu okunamadı.");

    public async Task<H2FoulJob> LatestAsync(CancellationToken ct) => await Job(await db.H2FoulRuns
        .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct) ?? throw new KeyNotFoundException(), ct);

    public async Task<H2FoulJob> GetAsync(Guid id, CancellationToken ct) => await Job(await db.H2FoulRuns
        .SingleOrDefaultAsync(r => r.Id == id, ct) ?? throw new KeyNotFoundException(), ct);

    public async Task<H2FoulJob> CancelAsync(Guid id, CancellationToken ct)
    {
        await db.H2FoulRuns.Where(r => r.Id == id && (r.Status == "queued" || r.Status == "running"))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "cancelled").SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
        return await GetAsync(id, ct);
    }

    public async Task<H2FoulReport?> FindReportAsync(Guid id, CancellationToken ct) => Read(await db.H2FoulRuns
        .Where(r => r.Status == "completed" && r.Id == id)
        .Select(r => r.ReportJson).SingleOrDefaultAsync(ct));
}

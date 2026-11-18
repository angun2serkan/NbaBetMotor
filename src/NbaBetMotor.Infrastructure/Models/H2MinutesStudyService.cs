using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.Models;

/// <summary>Stores definitions and reads genuine future result reports. R01 never executes or invents a test.</summary>
public sealed class H2MinutesStudyService(NbaDbContext db, TimeProvider clock) : IH2MinutesStudyService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public H2MinutesStudyOptions Options() => new(H2MinutesStudyProtocol.Models, H2MinutesStudyProtocol.CardWindows,
        H2MinutesStudyProtocol.Current, false);

    public async Task<H2MinutesTestDefinition> CreateDefinitionAsync(H2MinutesCreateDefinition request, CancellationToken token)
    {
        if (request is null) throw Invalid("Test tanımı gereklidir.");
        var key = Text(request.IdempotencyKey, 160, "İstek kimliği");
        var title = Text(request.Title, 160, "Test başlığı");
        var purpose = Text(request.Purpose, 4000, "Testin amacı");
        var model = Text(request.Model, 40, "Model");
        if (!H2MinutesStudyProtocol.Models.Any(x => x.Id == model)) throw Invalid("Ridge, Random Forest, CatBoost veya EBM modellerinden birini seçin.");
        if (!H2MinutesStudyProtocol.CardWindows.Any(x => x.Value == request.CardWindow)) throw Invalid("Kart penceresi 5, 10, 20 veya sezon içi (0) olmalıdır.");
        var protocol = JsonSerializer.Serialize(H2MinutesStudyProtocol.Current, Json);
        var hash = Hash(JsonSerializer.Serialize(new { title, purpose, model, cardWindow = request.CardWindow, protocol }, Json));
        var existing = await db.H2MinutesTestDefinitions.AsNoTracking().SingleOrDefaultAsync(x => x.IdempotencyKey == key, token);
        if (existing is not null) return SameRequest(existing, hash);
        var row = new H2MinutesTestDefinitionRecord
        {
            Id = Guid.NewGuid(), IdempotencyKey = key, RequestHash = hash, Title = title, Purpose = purpose,
            Model = model, CardWindow = request.CardWindow, ProtocolJson = protocol, CreatedAt = Microseconds(clock.GetUtcNow())
        };
        db.H2MinutesTestDefinitions.Add(row);
        try { await db.SaveChangesAsync(token); }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "h2_minutes_test_definitions_key_uq" })
        {
            db.Entry(row).State = EntityState.Detached;
            var winner = await db.H2MinutesTestDefinitions.AsNoTracking().SingleAsync(x => x.IdempotencyKey == key, token);
            return SameRequest(winner, hash);
        }
        return Definition(row);
    }

    public async Task<H2MinutesPage<H2MinutesTestDefinition>> ListDefinitionsAsync(int page, int pageSize, CancellationToken token)
    {
        Pagination(page, pageSize);
        var rows = db.H2MinutesTestDefinitions.AsNoTracking();
        var count = await rows.CountAsync(token);
        var selected = await rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToArrayAsync(token);
        return new(Array.AsReadOnly(selected.Select(Definition).ToArray()), page, pageSize, count);
    }

    public async Task<H2MinutesTestDefinition> GetDefinitionAsync(Guid id, CancellationToken token) =>
        Definition(await db.H2MinutesTestDefinitions.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token)
            ?? throw new KeyNotFoundException());

    public async Task<H2MinutesPage<H2MinutesReportListItem>> ListReportsAsync(int page, int pageSize, CancellationToken token)
    {
        Pagination(page, pageSize);
        var archivedTitles = db.Database.SqlQueryRaw<ComparisonTitle>("""
            SELECT p.id AS "Id",p.title AS "Title",p.created_at AS "CreatedAt"
            FROM ml.h2_comparison_reports p JOIN ml.h2_comparison_runs r ON p.run_id=r.id WHERE r.status='completed'
            UNION ALL
            SELECT id AS "Id",title AS "Title",created_at AS "CreatedAt" FROM ml.h2_published_research_reports
            UNION ALL
            SELECT id AS "Id",title AS "Title",created_at AS "CreatedAt" FROM ml.h2_allocation_reports WHERE document IS NOT NULL
            UNION ALL
            SELECT id AS "Id",title AS "Title",created_at AS "CreatedAt" FROM ml.h2_published_ablation_reports
            UNION ALL
            SELECT id AS "Id",title AS "Title",created_at AS "CreatedAt" FROM ml.h2_published_tuning_reports
            UNION ALL
            SELECT id AS "Id",title AS "Title",created_at AS "CreatedAt" FROM ml.h2_published_hurdle_reports
            UNION ALL
            SELECT id AS "Id",title AS "Title",created_at AS "CreatedAt" FROM ml.h2_published_usage_reports
            """);
        var rows = db.H2MinutesReports.AsNoTracking().Select(x => new { x.Id, x.Title, x.CreatedAt })
            .Concat(archivedTitles.Select(x => new { x.Id, x.Title, x.CreatedAt }))
            .Concat(db.H2FoulRuns.Where(x => x.Status == "completed").Select(x => new { x.Id, x.Title, x.CreatedAt }))
            .Concat(db.H2PerformanceRuns.Where(x => x.Status == "completed").Select(x => new { x.Id, x.Title, x.CreatedAt }))
            .Concat(db.H2DeviationRuns.Where(x => x.Status == "completed").Select(x => new { x.Id, x.Title, x.CreatedAt }))
            .Concat(db.H2DeviationRuns.Where(x => x.Status == "completed").Select(x => new { Id = x.MarginReportId, Title = x.MarginTitle, x.CreatedAt }))
            .Concat(db.H2TrendAnalysisRuns.Where(x => x.Status == "completed").Select(x => new { x.Id, x.Title, x.CreatedAt }))
            .Concat(db.H2RoleAnalysisRuns.Where(x => x.Status == "completed").Select(x => new { x.Id, x.Title, x.CreatedAt }))
            .Concat(db.H2SnapshotRuns.Where(x => x.Status == "completed").Select(x => new { x.Id, x.Title, x.CreatedAt }))
            .Concat(db.H2DataInventoryReports.AsNoTracking().Select(x => new { x.Id, x.Title, x.CreatedAt }));
        var count = await rows.CountAsync(token);
        // List reads never load full result payloads or every player prediction.
        var selected = await rows.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(x => new H2MinutesReportListItem(x.Id, x.Title)).ToArrayAsync(token);
        return new(Array.AsReadOnly(selected), page, pageSize, count);
    }

    public async Task<H2MinutesReport> GetReportAsync(Guid id, CancellationToken token)
    {
        var row = await db.H2MinutesReports.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token)
            ?? throw new KeyNotFoundException();
        if (Hash(row.PayloadJson) != row.PayloadHash) throw Corrupt();
        H2MinutesReport? report;
        try { report = JsonSerializer.Deserialize<H2MinutesReport>(row.PayloadJson, Json); }
        catch (JsonException) { throw Corrupt(); }
        if (report is null || report.Id != row.Id || report.Title != row.Title || report.Status != row.Status
            || report.CreatedAt != row.CreatedAt || report.TestDefinition?.Id != row.TestDefinitionId
            || report.Protocol?.Version != H2MinutesStudyProtocol.Version || report.SeasonResults is null || report.Notes is null
            || report.SeasonResults.Any(x => x is null || x.Metrics is null) || report.Notes.Any(x => x is null)
            || report.Status is not ("completed" or "partial" or "failed")) throw Corrupt();
        var definition = await GetDefinitionAsync(row.TestDefinitionId, token);
        if (JsonSerializer.Serialize(report.TestDefinition, Json) != JsonSerializer.Serialize(definition, Json)
            || JsonSerializer.Serialize(report.Protocol, Json) != JsonSerializer.Serialize(definition.Protocol, Json)
            || report.Purpose != definition.Purpose) throw Corrupt();
        ValidateMetrics(report.Metrics);
        if (report.SeasonResults.Select(x => x.SeasonEndYear).Distinct().Count() != report.SeasonResults.Count
            || report.SeasonResults.Any(x => !H2MinutesStudyProtocol.Current.SeasonEndYears.Contains(x.SeasonEndYear))) throw Corrupt();
        foreach (var season in report.SeasonResults) ValidateMetrics(season.Metrics);
        if (report.Status == "completed" && (report.Metrics is null || report.Metrics.PlayerGames <= 0
            || report.Metrics.MaeSeconds is null || report.Metrics.RmseSeconds is null || report.Metrics.BiasSeconds is null
            || report.SeasonResults.Count != H2MinutesStudyProtocol.Current.SeasonEndYears.Count)) throw Corrupt();
        return report;
    }

    private static H2MinutesTestDefinition SameRequest(H2MinutesTestDefinitionRecord row, string hash) =>
        row.RequestHash == hash ? Definition(row) : throw new H2MinutesStudyConflictException("Bu istek kimliği başka bir test tanımı için kullanılmış. Yeni bir test tanımı kaydedin.");

    private static H2MinutesTestDefinition Definition(H2MinutesTestDefinitionRecord row)
    {
        H2MinutesProtocol? protocol;
        try { protocol = JsonSerializer.Deserialize<H2MinutesProtocol>(row.ProtocolJson, Json); }
        catch (JsonException) { throw Corrupt(); }
        if (protocol is null || JsonSerializer.Serialize(protocol, Json) != JsonSerializer.Serialize(H2MinutesStudyProtocol.Current, Json)) throw Corrupt();
        var expectedHash = Hash(JsonSerializer.Serialize(new
        {
            title = row.Title, purpose = row.Purpose, model = row.Model, cardWindow = row.CardWindow, protocol = row.ProtocolJson
        }, Json));
        if (row.RequestHash != expectedHash) throw Corrupt();
        var name = H2MinutesStudyProtocol.Models.SingleOrDefault(x => x.Id == row.Model)?.Name ?? throw Corrupt();
        return new(row.Id, row.Title, row.Purpose, row.Model, name, row.CardWindow, row.CreatedAt, "definition_saved", protocol);
    }

    private static void ValidateMetrics(H2MinutesReportMetrics? value)
    {
        if (value is null) return;
        var values = new[] { value.MaeSeconds, value.RmseSeconds, value.BiasSeconds, value.ReferenceMaeSeconds, value.ImprovementPercent, value.Within120SecondsRate };
        if (value.Games < 0 || value.PlayerGames < 0 || value.ExcludedGames < 0 || value.TrainingMilliseconds < 0
            || value.ModelPredictions < 0 || value.ReferencePredictions < 0 || values.Any(x => x.HasValue && !double.IsFinite(x.Value))
            || value.MaeSeconds < 0 || value.RmseSeconds < 0 || value.ReferenceMaeSeconds < 0
            || value.Within120SecondsRate is < 0 or > 1) throw Corrupt();
    }

    private static string Text(string? value, int maximum, string field)
    {
        var result = value?.Trim();
        if (string.IsNullOrEmpty(result) || result.Length > maximum || result.Contains('\0'))
            throw Invalid($"{field} 1–{maximum} karakter arasında olmalıdır.");
        return result;
    }
    private static void Pagination(int page, int size)
    {
        if (page is < 1 or > 100000 || size is < 1 or > 100) throw Invalid("Geçerli sayfa ve 1–100 arası sayfa büyüklüğü gönderin.");
    }
    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    private static DateTimeOffset Microseconds(DateTimeOffset value) => new(value.UtcTicks - value.UtcTicks % 10, TimeSpan.Zero);
    private static H2MinutesStudyValidationException Invalid(string message) => new(message);
    private static H2MinutesStudyConflictException Corrupt() => new("Saklanan test veya raporun sürümü/doğrulaması geçersiz. Kayıt değiştirilmeden inceleme gereklidir.");
}

internal sealed record ComparisonTitle(Guid Id,string Title,DateTimeOffset CreatedAt);

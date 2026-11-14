using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2RoleAnalysis;

public sealed class H2RoleAnalysisBuilder(NbaDbContext db, TimeProvider clock)
{
    // One lock for this queue across all API processes. The owning session also writes the season checkpoints.
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var claim = new NpgsqlCommand("SELECT pg_try_advisory_lock(186872682,14)", connection);
        if (await claim.ExecuteScalarAsync(ct) is not true) return false;
        try
        {
            var run = await db.H2RoleAnalysisRuns.Where(r => r.Status == "queued" || r.Status == "running")
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).FirstOrDefaultAsync(ct);
            if (run == null) return false;
            try
            {
                var claimed = await db.H2RoleAnalysisRuns.Where(r => r.Id == run.Id && (r.Status == "running" || r.Status == "queued"))
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "running"), ct);
                if (claimed == 1) await Analyze(run, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var reason = ex is InvalidDataException or H2MinutesStudyConflictException ? ex.Message : $"Analiz tamamlanamadı ({ex.GetType().Name}).";
                await db.H2RoleAnalysisRuns.Where(r => r.Id == run.Id && r.Status == "running")
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "failed").SetProperty(r => r.Error, reason)
                        .SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
                throw;
            }
            return true;
        }
        finally
        {
            if (connection.State == ConnectionState.Open)
            {
                await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(186872682,14)", connection);
                await release.ExecuteScalarAsync(CancellationToken.None);
            }
        }
    }

    private async Task Analyze(H2RoleAnalysisRun run, CancellationToken ct)
    {
        var source = await R04Source.OpenAsync(db, run.SourceRunId, ct);
        var finished = await db.H2RoleAnalysisSeasons.Where(s => s.RunId == run.Id).Select(s => s.SeasonEndYear).ToListAsync(ct);
        foreach (var year in H2MinutesStudyProtocol.Current.SeasonEndYears.Except(finished))
        {
            if (!await IsRunning(run.Id, ct)) return;
            var data = await db.H2RoleSeasonData.SingleOrDefaultAsync(s => s.SourceRunId == run.SourceRunId && s.Version == H2RoleArchive.Version && s.SeasonEndYear == year, ct);
            R04SeasonArchive season;
            if (data == null)
            {
                var games = new List<R04Game>();
                await foreach (var game in source.ReadSeasonAsync(year, ct)) games.Add(game);
                season = new(run.SourceRunId, year, H2RoleArchive.Version, games.ToArray());
                data = H2RoleArchive.Pack(season);
                db.H2RoleSeasonData.Add(data);
            }
            else season = H2RoleArchive.Unpack(data);
            var analyzer = new R04Analyzer(season.Games, run.ToleranceSeconds, run.MinGames);
            var summary = analyzer.Summary(year);
            if (!await IsRunning(run.Id, ct)) return;
            db.Add(new H2RoleAnalysisSeason
            {
                RunId = run.Id,
                SeasonEndYear = year,
                DataHash = data.Hash,
                SummaryJson = JsonSerializer.Serialize(summary, H2RoleArchive.Json)
            });
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }
        var json = await db.H2RoleAnalysisSeasons.Where(s => s.RunId == run.Id).OrderBy(s => s.SeasonEndYear)
            .Select(s => s.SummaryJson).ToArrayAsync(ct);
        if (json.Length != H2MinutesStudyProtocol.Current.SeasonEndYears.Count) throw new InvalidDataException("R04 için dört sezon sonucu gereklidir.");
        var report = new H2RoleReport(run.Id, run.Title, run.CreatedAt, run.SourceRunId, source.Report.InputHash, source.Report.TargetHash,
            run.ToleranceSeconds, run.MinGames, json.Select(s => JsonSerializer.Deserialize<JsonElement>(s)).ToArray(),
            ["Karşılaştırma aynı sezondaki önceki maç günlerini kullanır. Ekim–Aralık 2022 kayıtları Ocak 2023 maçları için geçmiş sağlar.",
                "H1 sıfırı yalnız H1 sıfırıyla eşleşir. Ortalama H2 tüm geçerli süreleri, oynadığındaki ortalama H2 yalnız pozitif süreleri kapsar.",
                "Başlangıç oyuncusu ile pozisyonundaki birinci tercih ayrı alanlardır. Birden fazla pozisyonda listelenen oyuncu takım toplamında bir kez sayılır.",
                "İkinci tercihin geçmiş maçları aynı takım, ana pozisyon, ikinci sıra ve birinci tercihin kadroda bulunma durumuyla eşleştirilir. Kadrodaki birinci tercihin H1 sıfırı ayrıca gösterilir.",
                "Takım dağılımı, tüm H2 süreleri gözlenen takımlardaki gerçek süreleri kullanır. 120 oyuncu-dakikasından sapmalar ayrıca sayılır.",
             "Kapsam, benzer maç sayısı seçilen eşiğe ulaşan oyuncu-maçların payıdır. Tahmin hatası karşılaştırması R06’da yapılacak."])
             { EligibleRosterVersion = source.Report.EligibleRosterVersion };
        var payload = JsonSerializer.Serialize(report, H2RoleArchive.Json);
        await db.H2RoleAnalysisRuns.Where(r => r.Id == run.Id && r.Status == "running")
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "completed").SetProperty(r => r.ReportJson, payload)
                .SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
    }

    private Task<bool> IsRunning(Guid id, CancellationToken ct) =>
        db.H2RoleAnalysisRuns.AnyAsync(r => r.Id == id && r.Status == "running", ct);
}

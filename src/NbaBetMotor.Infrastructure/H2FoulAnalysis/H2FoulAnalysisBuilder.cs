using System.Data;
using System.Text.Json;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using NbaBetMotor.Infrastructure.H2TrendAnalysis;
using NbaBetMotor.Infrastructure.H2DeviationAnalysis;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2FoulAnalysis;

public sealed class H2FoulAnalysisBuilder(NbaDbContext db, TimeProvider clock)
{
    // One lock for this queue across all API processes. The owning session also writes the season checkpoints.
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var claim = new NpgsqlCommand("SELECT pg_try_advisory_lock(186872682,17)", connection);
        if (await claim.ExecuteScalarAsync(ct) is not true) return false;
        try
        {
            var run = await db.H2FoulRuns.Where(r => r.Status == "queued" || r.Status == "running")
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).FirstOrDefaultAsync(ct);
            if (run == null) return false;
            try
            {
                var claimed = await db.H2FoulRuns.Where(r => r.Id == run.Id && (r.Status == "running" || r.Status == "queued"))
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "running"), ct);
                if (claimed == 1) await Analyze(run, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var reason = ex is InvalidDataException or H2MinutesStudyConflictException ? ex.Message : $"Analiz tamamlanamadı ({ex.GetType().Name}).";
                await db.H2FoulRuns.Where(r => r.Id == run.Id && r.Status == "running")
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
                await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(186872682,17)", connection);
                await release.ExecuteScalarAsync(CancellationToken.None);
            }
        }
    }

    private async Task Analyze(H2FoulRun run, CancellationToken ct)
    {
        var source = await db.H2DeviationRuns.AsNoTracking().SingleAsync(r => r.Id == run.SourceRunId && r.Status == "completed", ct);
        var reference = JsonSerializer.Deserialize<H2DeviationReport>(source.ReportJson!, H2RoleArchive.Json)
            ?? throw new InvalidDataException("R06 raporu okunamadı.");
        var baseline = await db.H2TrendAnalysisRuns.AsNoTracking().SingleAsync(r => r.Id == source.SourceRunId && r.Status == "completed", ct);
        var baselineReport = JsonSerializer.Deserialize<H2TrendReport>(baseline.ReportJson!, H2RoleArchive.Json);
        var snapshot = await R04Source.OpenAsync(db, baseline.SourceRunId, ct);
        if (reference.Id != source.Id || reference.SourceRunId != baseline.Id || reference.SnapshotRunId != snapshot.Report.Id
            || baselineReport?.Id != baseline.Id || baselineReport.SourceRunId != snapshot.Report.Id
            || reference.HistoryWindow != 10 || reference.MinGames != 5 || baseline.PeerWeight != 5 || baseline.ToleranceSeconds != 60 || baseline.MinGames != 5
            || reference.SourceInputHash != snapshot.Report.InputHash || reference.SourceTargetHash != snapshot.Report.TargetHash
            || baselineReport.SourceInputHash != reference.SourceInputHash || baselineReport.SourceTargetHash != reference.SourceTargetHash
            || !reference.Seasons.Select(s => s.SeasonEndYear).Order().SequenceEqual(H2MinutesStudyProtocol.Current.SeasonEndYears.Order()))
            throw new InvalidDataException("R07 için R03, R05 ve R06 kaynak sürümleri uyuşmuyor.");

        var seasons = new List<H2FoulSeasonReport>();
        var allForecasts = new List<R07Forecast>();
        var allTargets = new Dictionary<(long GameId, long PlayerId), int?>();
        foreach (var expected in reference.Seasons.OrderBy(s => s.SeasonEndYear))
        {
            if (!await Running(run.Id, ct)) return;
            var year = expected.SeasonEndYear;
            var baselineSeason = await db.H2TrendAnalysisSeasons.AsNoTracking().SingleAsync(s => s.RunId == baseline.Id && s.SeasonEndYear == year, ct);
            var referenceSeason = await db.H2DeviationSeasons.AsNoTracking().SingleAsync(s => s.RunId == source.Id && s.SeasonEndYear == year, ct);
            var referenceBaseline = baselineReport.Seasons.Single(s => s.SeasonEndYear == year);
            if (expected.ForecastHash != referenceSeason.ForecastHash || expected.SourceForecastHash != baselineSeason.ForecastHash
                || referenceBaseline.ForecastHash != baselineSeason.ForecastHash || referenceBaseline.DataHash != baselineSeason.DataHash)
                throw new InvalidDataException("R07 kaynak tahmin arşivi yayımlanmış raporla uyuşmuyor.");
            var games = (await H2TrendArchive.ReadSourceAsync(db, baseline.SourceRunId, year, baselineSeason.DataHash, ct)).Games;
            var checkpoint = await db.H2FoulSeasons.AsNoTracking().SingleOrDefaultAsync(s => s.RunId == run.Id && s.SeasonEndYear == year, ct);
            if (checkpoint == null)
            {
                var inputs = await R07Source.ReadAsync(db, baseline.SourceRunId, games, H2TrendArchive.Unpack(baselineSeason),
                    H2DeviationArchive.Unpack(referenceSeason), ct);
                var forecasts = R07Engine.ForecastSeason(inputs);
                if (!await Running(run.Id, ct)) return;
                db.Add(H2FoulArchive.Pack(run.Id, year, forecasts));
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                checkpoint = await db.H2FoulSeasons.AsNoTracking().SingleAsync(s => s.RunId == run.Id && s.SeasonEndYear == year, ct);
            }
            var rows = H2FoulArchive.Unpack(checkpoint);
            var actual = games.Where(g => g.IsScored).SelectMany(g => g.Players.Select(p => (g.GameId, p.PlayerId, p.H2Seconds)))
                .ToDictionary(x => (x.GameId, x.PlayerId), x => x.H2Seconds);
            if (actual.Count != rows.Length || rows.Length != expected.PlayerGames)
                throw new InvalidDataException("R07 değerlendirme kapsamı R06 ile eşleşmiyor.");
            var summary = R07Engine.Summarize(rows, actual, run.H1BandMinutes);
            seasons.Add(new(year, expected.Games, expected.HistoryOnlyGames, rows.Length, checkpoint.ForecastHash,
                referenceSeason.ForecastHash, JsonSerializer.SerializeToElement(summary, H2RoleArchive.Json)));
            allForecasts.AddRange(rows);
            foreach (var pair in actual) allTargets.Add(pair.Key, pair.Value);
        }
        var report = new H2FoulReport(run.Id, run.Title, run.CreatedAt, "foul_load_analysis",
            "Benzer ilk yarı süresinde ve rolde, kişisel faul yükünün H2 süresiyle ilişkisini ve devre farkına göre tahmin hatasındaki değişimi inceler.",
            source.Id, baseline.Id, snapshot.Report.Id, reference.SourceInputHash, reference.SourceTargetHash, run.H1BandMinutes, seasons,
            JsonSerializer.SerializeToElement(R07Engine.Summarize(allForecasts, allTargets, run.H1BandMinutes), H2RoleArchive.Json),
            ["Günün maçları için yalnız önceki maç günlerinden öğrenilir. Ortak oyuncu-maçlar üzerinde faul bilgisinin ek katkısı ölçülür.",
             "Pozitif imzalı hata fazla, negatif hata eksik tahmini gösterir. MAE mutlak hatanın ortalamasıdır.",
             "Devre skor farkı oyuncunun takımı açısından hesaplanır. Skor aralıkları sonuçları incelemek için kullanılır."]);
        var json = JsonSerializer.Serialize(report, H2RoleArchive.Json);
        await db.H2FoulRuns.Where(r => r.Id == run.Id && r.Status == "running")
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "completed").SetProperty(r => r.ReportJson, json)
                .SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
    }

    private Task<bool> Running(Guid id, CancellationToken ct) => db.H2FoulRuns.AnyAsync(r => r.Id == id && r.Status == "running", ct);
}

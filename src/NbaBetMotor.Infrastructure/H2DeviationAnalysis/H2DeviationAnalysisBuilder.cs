using System.Data;
using System.Text.Json;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using NbaBetMotor.Infrastructure.H2TrendAnalysis;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2DeviationAnalysis;

public sealed class H2DeviationAnalysisBuilder(NbaDbContext db, TimeProvider clock)
{
    // One lock for this queue across all API processes. The owning session also writes the season checkpoints.
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var claim = new NpgsqlCommand("SELECT pg_try_advisory_lock(186872682,16)", connection);
        if (await claim.ExecuteScalarAsync(ct) is not true) return false;
        try
        {
            var run = await db.H2DeviationRuns.Where(r => r.Status == "queued" || r.Status == "running")
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).FirstOrDefaultAsync(ct);
            if (run == null) return false;
            try
            {
                var claimed = await db.H2DeviationRuns.Where(r => r.Id == run.Id && (r.Status == "running" || r.Status == "queued"))
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "running"), ct);
                if (claimed == 1) await Analyze(run, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var reason = ex is InvalidDataException or H2MinutesStudyConflictException ? ex.Message : $"Analiz tamamlanamadı ({ex.GetType().Name}).";
                await db.H2DeviationRuns.Where(r => r.Id == run.Id && r.Status == "running")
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
                await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(186872682,16)", connection);
                await release.ExecuteScalarAsync(CancellationToken.None);
            }
        }
    }

    private async Task Analyze(H2DeviationRun run, CancellationToken ct)
    {
        var baseline = await db.H2TrendAnalysisRuns.AsNoTracking().SingleAsync(r => r.Id == run.SourceRunId && r.Status == "completed", ct);
        var baselineReport = JsonSerializer.Deserialize<H2TrendReport>(baseline.ReportJson!, H2RoleArchive.Json);
        var snapshot = await R04Source.OpenAsync(db, baseline.SourceRunId, ct);
        if (baselineReport?.Id != baseline.Id || baselineReport.SourceRunId != snapshot.Report.Id
            || baselineReport.SourceInputHash != snapshot.Report.InputHash || baselineReport.SourceTargetHash != snapshot.Report.TargetHash
            || baselineReport.EligibleRosterVersion != snapshot.Report.EligibleRosterVersion
            || !baselineReport.Seasons.Select(s => s.SeasonEndYear).Order().SequenceEqual(H2MinutesStudyProtocol.Current.SeasonEndYears.Order()))
            throw new InvalidDataException("R05 yayını ve R03 kaynak sürümü uyuşmuyor.");

        var allForecasts = new List<R06Forecast>();
        var allActual = new Dictionary<(long GameId, long PlayerId), int?>();
        var seasons = new List<H2DeviationSeasonReport>();
        var byMargin = new List<H2DeviationSeasonReport>();
        foreach (var expected in baselineReport.Seasons.OrderBy(s => s.SeasonEndYear))
        {
            if (!await Running(run.Id, ct)) return;
            var year = expected.SeasonEndYear;
            var baselineSeason = await db.H2TrendAnalysisSeasons.AsNoTracking().SingleAsync(s => s.RunId == baseline.Id && s.SeasonEndYear == year, ct);
            if (expected.DataHash != baselineSeason.DataHash || expected.ForecastHash != baselineSeason.ForecastHash)
                throw new InvalidDataException("R05 tahmin veya kadro arşivi raporla uyuşmuyor.");
            var games = (await H2TrendArchive.ReadSourceAsync(db, baseline.SourceRunId, year, baselineSeason.DataHash, ct)).Games;
            var checkpoint = await db.H2DeviationSeasons.AsNoTracking().SingleOrDefaultAsync(s => s.RunId == run.Id && s.SeasonEndYear == year, ct);
            if (checkpoint == null)
            {
                var inputs = await R06Source.ReadAsync(db, baseline.SourceRunId, games, H2TrendArchive.Unpack(baselineSeason), ct);
                var predictions = R06Engine.ForecastSeason(inputs, run.HistoryWindow, run.MinGames);
                if (!await Running(run.Id, ct)) return;
                db.Add(H2DeviationArchive.Pack(run.Id, year, predictions));
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                checkpoint = await db.H2DeviationSeasons.AsNoTracking().SingleAsync(s => s.RunId == run.Id && s.SeasonEndYear == year, ct);
            }
            // Always evaluate the published forecast bytes, also after a worker restart.
            var rows = H2DeviationArchive.Unpack(checkpoint);
            var actual = games.Where(g => g.IsScored).SelectMany(g => g.Players.Select(p => (g.GameId, p.PlayerId, p.H2Seconds)))
                .ToDictionary(x => (x.GameId, x.PlayerId), x => x.H2Seconds);
            if (rows.Length != expected.PlayerGames || actual.Count != expected.PlayerGames)
                throw new InvalidDataException("R06 değerlendirme kapsamı R05 oyuncu-maç kapsamıyla eşleşmiyor.");
            var season = new H2DeviationSeasonReport(year, expected.Games, expected.HistoryOnlyGames, rows.Length, checkpoint.ForecastHash,
                baselineSeason.ForecastHash, Summary(rows, actual, false));
            seasons.Add(season);
            byMargin.Add(season with { Evaluation = Summary(rows, actual, true) });
            allForecasts.AddRange(rows);
            foreach (var pair in actual) allActual.Add(pair.Key, pair.Value);
        }
        var main = new H2DeviationReport(run.Id, run.Title, run.CreatedAt, "h1_deviation_analysis",
            "R05 hata yönünü oyuncu gruplarında inceler. Güncel H1’in alışılmış süreden farkını ve Q1/Q2 düzeninin tahmine katkısını ölçer.",
            baseline.Id, baseline.SourceRunId, snapshot.Report.InputHash, snapshot.Report.TargetHash, run.HistoryWindow, run.MinGames,
            seasons, Summary(allForecasts, allActual, false),
            ["Hata, tahmin eksi gerçekleşen H2 süresidir. Pozitif değer yüksek tahmin, negatif değer düşük tahmin demektir.",
             "Maç günü başlamadan önceki aynı sezon verileri kullanılır. Oyuncunun alışılmış H1 süresi yeni takım döneminde yeniden hesaplanır.",
             "Tahminler gerçekleşen H2 ile karşılaştırılmadan önce sezon arşivine kaydedilir. Her karşılaştırma iki yöntemin ortak kayıtları üzerinde yapılır."]);
        var margin = main with
        {
            Id = run.MarginReportId, Title = run.MarginTitle, ReportType = "halftime_margin_audit",
            Purpose = "Devrede beraber, önde ve geride olan takımlarda skor farkının büyüklüğüne göre R05 tahmin hatasının yönünü ve miktarını ölçer.",
            Seasons = byMargin, Evaluation = Summary(allForecasts, allActual, true),
            Notes = ["Skor farkı, takımın devre skoru eksi rakibinin devre skorudur. Beraberlik ayrı gösterilir.",
                "İncelenen tahmin yayımlanmış R05 birleşik beklentisidir. Maç sonu farkı ve ikinci yarıdaki gidişat gruplamada kullanılmaz.",
                "Yüksek ve düşük tahmin oranları hata sıklığını, ortalama imzalı hata yönü, ortalama mutlak hata ise büyüklüğü gösterir."]
        };
        await db.H2DeviationRuns.Where(r => r.Id == run.Id && r.Status == "running")
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "completed")
                .SetProperty(r => r.ReportJson, JsonSerializer.Serialize(main, H2RoleArchive.Json))
                .SetProperty(r => r.MarginReportJson, JsonSerializer.Serialize(margin, H2RoleArchive.Json))
                .SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
    }

    private static JsonElement Summary(IReadOnlyList<R06Forecast> forecasts, IReadOnlyDictionary<(long, long), int?> actual, bool margin) =>
        JsonSerializer.SerializeToElement(R06Engine.Summarize(forecasts, actual, margin), H2RoleArchive.Json);

    private Task<bool> Running(Guid runId, CancellationToken ct) => db.H2DeviationRuns.AnyAsync(r => r.Id == runId && r.Status == "running", ct);
}

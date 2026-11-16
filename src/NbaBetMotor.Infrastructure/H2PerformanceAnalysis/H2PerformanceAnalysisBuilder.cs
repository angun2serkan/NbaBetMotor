using System.Data;
using System.Text.Json;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using NbaBetMotor.Infrastructure.H2TrendAnalysis;
using NbaBetMotor.Infrastructure.H2FoulAnalysis;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

public sealed class H2PerformanceAnalysisBuilder(NbaDbContext db, TimeProvider clock)
{
    // One lock for this queue across all API processes. The owning session also writes the season checkpoints.
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var claim = new NpgsqlCommand("SELECT pg_try_advisory_lock(186872682,18)", connection);
        if (await claim.ExecuteScalarAsync(ct) is not true) return false;
        try
        {
            var run = await db.H2PerformanceRuns.Where(r => r.Status == "queued" || r.Status == "running")
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).FirstOrDefaultAsync(ct);
            if (run == null) return false;
            try
            {
                var claimed = await db.H2PerformanceRuns.Where(r => r.Id == run.Id && (r.Status == "running" || r.Status == "queued"))
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "running"), ct);
                if (claimed == 1) await Analyze(run, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var reason = ex is InvalidDataException or H2MinutesStudyConflictException ? ex.Message : $"Analiz tamamlanamadı ({ex.GetType().Name}).";
                await db.H2PerformanceRuns.Where(r => r.Id == run.Id && r.Status == "running")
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
                await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(186872682,18)", connection);
                await release.ExecuteScalarAsync(CancellationToken.None);
            }
        }
    }

    private async Task Analyze(H2PerformanceRun run, CancellationToken ct)
    {
        var source = await db.H2FoulRuns.AsNoTracking().SingleAsync(r => r.Id == run.SourceRunId && r.Status == "completed", ct);
        var reference = JsonSerializer.Deserialize<H2FoulReport>(source.ReportJson!, H2RoleArchive.Json)
            ?? throw new InvalidDataException("R07 raporu okunamadı.");
        var baseline = await db.H2TrendAnalysisRuns.AsNoTracking().SingleAsync(r => r.Id == reference.BaselineRunId && r.Status == "completed", ct);
        var baselineReport = JsonSerializer.Deserialize<H2TrendReport>(baseline.ReportJson!, H2RoleArchive.Json);
        var snapshot = await R04Source.OpenAsync(db, baseline.SourceRunId, ct);
        if (reference.Id != source.Id || reference.BaselineRunId != baseline.Id || reference.SourceRunId != source.SourceRunId || reference.SnapshotRunId != snapshot.Report.Id
            || baselineReport?.Id != baseline.Id || baselineReport.SourceRunId != snapshot.Report.Id
            || source.H1BandMinutes != 2 || baseline.PeerWeight != 5 || baseline.ToleranceSeconds != 60 || baseline.MinGames != 5
            || reference.SourceInputHash != snapshot.Report.InputHash || reference.SourceTargetHash != snapshot.Report.TargetHash
            || baselineReport.SourceInputHash != reference.SourceInputHash || baselineReport.SourceTargetHash != reference.SourceTargetHash
            || !reference.Seasons.Select(s => s.SeasonEndYear).Order().SequenceEqual(H2MinutesStudyProtocol.Current.SeasonEndYears.Order()))
            throw new InvalidDataException("R08 için R03, R05 ve R07 kaynak sürümleri uyuşmuyor.");

        var seasons = new List<H2PerformanceSeasonReport>();
        var allForecasts = new List<R08Forecast>();
        var allTargets = new Dictionary<(long GameId, long PlayerId), int?>();
        foreach (var expected in reference.Seasons.OrderBy(s => s.SeasonEndYear))
        {
            if (!await Running(run.Id, ct)) return;
            var year = expected.SeasonEndYear;
            var baselineSeason = await db.H2TrendAnalysisSeasons.AsNoTracking().SingleAsync(s => s.RunId == baseline.Id && s.SeasonEndYear == year, ct);
            var referenceSeason = await db.H2FoulSeasons.AsNoTracking().SingleAsync(s => s.RunId == source.Id && s.SeasonEndYear == year, ct);
            var referenceBaseline = baselineReport.Seasons.Single(s => s.SeasonEndYear == year);
            if (expected.ForecastHash != referenceSeason.ForecastHash || referenceBaseline.ForecastHash != baselineSeason.ForecastHash || referenceBaseline.DataHash != baselineSeason.DataHash)
                throw new InvalidDataException("R07 kaynak tahmin arşivi yayımlanmış raporla uyuşmuyor.");
            var games = (await H2TrendArchive.ReadSourceAsync(db, baseline.SourceRunId, year, baselineSeason.DataHash, ct)).Games;
            var checkpoint = await db.H2PerformanceSeasons.AsNoTracking().SingleOrDefaultAsync(s => s.RunId == run.Id && s.SeasonEndYear == year, ct);
            if (checkpoint == null)
            {
                var inputs = await R08Source.ReadAsync(db, baseline.SourceRunId, games, H2TrendArchive.Unpack(baselineSeason),
                    H2FoulArchive.Unpack(referenceSeason), ct);
                var forecasts = R08Engine.ForecastSeason(inputs, run.CardWindow);
                if (!await Running(run.Id, ct)) return;
                var packed = forecasts.GroupBy(f => f.GameId).Select(g => H2PerformanceArchive.Pack(run.Id, g)).ToArray();
                checkpoint = new() { RunId = run.Id, SeasonEndYear = year, ForecastHash = H2PerformanceArchive.SeasonHash(packed) };
                db.Add(checkpoint);
                db.AddRange(packed);
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
            }
            var archived = await db.H2PerformanceGames.AsNoTracking()
                .Where(g => g.RunId == run.Id && g.SeasonEndYear == year).OrderBy(g => g.GameDate).ThenBy(g => g.GameId).ToArrayAsync(ct);
            if (H2PerformanceArchive.SeasonHash(archived) != checkpoint.ForecastHash)
                throw new InvalidDataException("R08 sezonunun maç listesi arşivle uyuşmuyor.");
            var rows = archived.SelectMany(H2PerformanceArchive.Unpack).ToArray();
            var actual = games.Where(g => g.IsScored).SelectMany(g => g.Players.Select(p => (g.GameId, p.PlayerId, p.H2Seconds)))
                .ToDictionary(x => (x.GameId, x.PlayerId), x => x.H2Seconds);
            if (actual.Count != rows.Length || rows.Length != expected.PlayerGames)
                throw new InvalidDataException("R08 değerlendirme kapsamı R07 ile eşleşmiyor.");
            var summary = R08Engine.Summarize(rows, actual, run.CardWindow);
            seasons.Add(new(year, expected.Games, expected.HistoryOnlyGames, rows.Length, checkpoint.ForecastHash,
                referenceSeason.ForecastHash, JsonSerializer.SerializeToElement(summary, H2RoleArchive.Json)));
            allForecasts.AddRange(rows);
            foreach (var pair in actual) allTargets.Add(pair.Key, pair.Value);
        }
        var report = new H2PerformanceReport(run.Id, run.Title, run.CreatedAt, "halftime_performance_analysis",
            "İlk yarı üretimini oyuncunun aynı sürede beklenen üretimiyle karşılaştırır. Ham istatistiklerin ve kişisel sapmaların H2 süre tahminine katkısını ölçer.",
            source.Id, baseline.Id, snapshot.Report.Id, reference.SourceInputHash, reference.SourceTargetHash, run.CardWindow, seasons,
            JsonSerializer.SerializeToElement(R08Engine.Summarize(allForecasts, allTargets, run.CardWindow), H2RoleArchive.Json),
            ["Günün maçları için yalnız önceki maç günlerinden öğrenilir. Ortak oyuncu-maçlarda performans bilgisinin ek katkısı ölçülür.",
             "Pozitif imzalı hata fazla, negatif hata eksik tahmini gösterir. MAE mutlak hatanın ortalamasıdır.",
             "Devre skor farkı oyuncunun takımı açısından hesaplanır. Skor aralıkları sonuçları incelemek için kullanılır."]);
        var json = JsonSerializer.Serialize(report, H2RoleArchive.Json);
        await db.H2PerformanceRuns.Where(r => r.Id == run.Id && r.Status == "running")
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "completed").SetProperty(r => r.ReportJson, json)
                .SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
    }

    private Task<bool> Running(Guid id, CancellationToken ct) => db.H2PerformanceRuns.AnyAsync(r => r.Id == id && r.Status == "running", ct);
}

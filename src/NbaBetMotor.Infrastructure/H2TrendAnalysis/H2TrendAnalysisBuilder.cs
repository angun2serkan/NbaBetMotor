using System.Data;
using System.Text.Json;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2TrendAnalysis;

public sealed class H2TrendAnalysisBuilder(NbaDbContext db, TimeProvider clock)
{
    // One lock for this queue across all API processes. The owning session also writes the season checkpoints.
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        await db.Database.OpenConnectionAsync(ct);
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        await using var claim = new NpgsqlCommand("SELECT pg_try_advisory_lock(186872682,15)", connection);
        if (await claim.ExecuteScalarAsync(ct) is not true) return false;
        try
        {
            var run = await db.H2TrendAnalysisRuns.Where(r => r.Status == "queued" || r.Status == "running")
                .OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).FirstOrDefaultAsync(ct);
            if (run == null) return false;
            try
            {
                var claimed = await db.H2TrendAnalysisRuns.Where(r => r.Id == run.Id && (r.Status == "running" || r.Status == "queued"))
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "running"), ct);
                if (claimed == 1) await Analyze(run, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var reason = ex is InvalidDataException or H2MinutesStudyConflictException ? ex.Message : $"Analiz tamamlanamadı ({ex.GetType().Name}).";
                await db.H2TrendAnalysisRuns.Where(r => r.Id == run.Id && r.Status == "running")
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
                await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(186872682,15)", connection);
                await release.ExecuteScalarAsync(CancellationToken.None);
            }
        }
    }

    private async Task Analyze(H2TrendAnalysisRun run, CancellationToken ct)
    {
        var source = await R04Source.OpenAsync(db, run.SourceRunId, ct);
        if (source.Report.EligibleRosterVersion != H2SnapshotReport.CurrentRoster)
            throw new InvalidDataException("R05 için uygun çeyrek kadrosu yayını gerekiyor.");

        Dictionary<long, string?>? previousTeams = null;
        var summaries = new List<H2TrendSeason>();
        var metrics = new List<R05MetricsSummary>();
        foreach (var year in H2MinutesStudyProtocol.Current.SeasonEndYears.Order())
        {
            if (!await IsRunning(run.Id, ct)) return;
            var season = await db.H2TrendAnalysisSeasons.AsNoTracking()
                .SingleOrDefaultAsync(s => s.RunId == run.Id && s.SeasonEndYear == year, ct);
            R04SeasonArchive archive;
            if (season == null)
            {
                var input = await H2RoleArchive.GetOrCreateSeasonAsync(db, source, year, ct);
                archive = input.Season;
                var analyzer = new R05Analyzer(archive.Games, run.ToleranceSeconds, run.MinGames, run.PeerWeight, previousTeams);
                var (bytes, hash) = H2TrendArchive.Pack(analyzer.Rows);
                if (!await IsRunning(run.Id, ct)) return;
                db.Add(new H2TrendAnalysisSeason
                {
                    RunId = run.Id, SeasonEndYear = year, DataHash = input.Hash, Forecasts = bytes, ForecastHash = hash
                });
                await db.SaveChangesAsync(ct);
                db.ChangeTracker.Clear();
                // Score exactly the persisted forecast payload, including when resuming after a stop.
                season = await db.H2TrendAnalysisSeasons.AsNoTracking()
                    .SingleAsync(s => s.RunId == run.Id && s.SeasonEndYear == year, ct);
            }
            else archive = await H2TrendArchive.ReadSourceAsync(db, run.SourceRunId, year, season.DataHash, ct);

            previousTeams = H2TrendArchive.LastTeamNames(archive.Games);
            var rows = H2TrendArchive.Unpack(season);
            var evaluation = R05Evaluation.Score(year, rows, archive.Games);
            var summary = new H2TrendSeason(year, archive.Games.Count(g => g.IsScored), archive.Games.Count(g => !g.IsScored),
                rows.Length, season.DataHash, season.ForecastHash, JsonSerializer.SerializeToElement(evaluation, H2RoleArchive.Json),
                Examples(rows));
            var summaryJson = JsonSerializer.Serialize(summary, H2RoleArchive.Json);
            await db.H2TrendAnalysisSeasons.Where(s => s.RunId == run.Id && s.SeasonEndYear == year)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.SummaryJson, summaryJson), ct);
            summaries.Add(summary);
            metrics.Add(evaluation);
        }

        var report = new H2TrendReport(run.Id, run.Title, run.CreatedAt, run.SourceRunId, source.Report.InputHash,
            source.Report.TargetHash, run.ToleranceSeconds, run.MinGames, run.PeerWeight, summaries,
            JsonSerializer.SerializeToElement(R05Evaluation.Combine(metrics), H2RoleArchive.Json),
            ["Her maç için geçmiş, maç gününden önce biter. Gerçekleşen H2 ile karşılaştırmadan önce tahminler kaydedilir.",
             "Oyuncunun takım dönemi, arşivdeki aday kadrolarda görülen takım değişiminde ve sezon başında yeniden başlar.",
             "Eşleşen ilk yarı ve kadro koşullarındaki maç sayıları, sonucun hangi örneklere dayandığını gösterir.",
             "Kadroda yer almama nedeni gözlenmez. Yüzdeler ve hatalar ilgili grubun örnek sayısıyla birlikte okunur."]);
        var json = JsonSerializer.Serialize(report, H2RoleArchive.Json);
        await db.H2TrendAnalysisRuns.Where(r => r.Id == run.Id && r.Status == "running")
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, "completed").SetProperty(r => r.ReportJson, json)
                .SetProperty(r => r.CompletedAt, clock.GetUtcNow()), ct);
    }

    private static H2TrendExample[] Examples(R05PlayerRow[] rows) => rows.Where(r => r.IsTransfer)
        .GroupBy(r => r.TeamGameNumber <= 5 ? 1 : r.TeamGameNumber <= 10 ? 2 : 3).OrderBy(g => g.Key)
        .Select(group => group.OrderByDescending(r => r.PersonalMatches > 0 && r.PeerMatches > 0)
            .ThenByDescending(r => r.BlendedSeconds.HasValue).ThenBy(r => r.GameDate)
            .ThenBy(r => r.GameId).ThenBy(r => r.PlayerId).First())
        .Select(r => new H2TrendExample(r.GameId, r.GameDate, r.PlayerId, r.PlayerName,
            r.TeamSeasonId, r.TeamName, r.TeamGameNumber, r.PersonalMatches, r.PeerMatches)).ToArray();

    private Task<bool> IsRunning(Guid id, CancellationToken ct) =>
        db.H2TrendAnalysisRuns.AnyAsync(r => r.Id == id && r.Status == "running", ct);
}

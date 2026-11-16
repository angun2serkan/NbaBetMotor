using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Infrastructure.H2PerformanceAnalysis;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyPerformancePublication(HttpClient client, IServiceProvider services)
    {
        const string path = "/api/models/h2-minutes/performance-analyses";
        await Error(client, HttpMethod.Get, path + "/latest", HttpStatusCode.NotFound);
        var settings = new H2PerformanceRequest("r08-default");
        await Error(client, HttpMethod.Post, path, HttpStatusCode.BadRequest, settings with { CardWindow = "month" });

        async Task<H2PerformanceJob> Start(H2PerformanceRequest body)
        {
            using var response = await client.PostAsJsonAsync(path, body);
            Check(response.StatusCode == HttpStatusCode.Accepted, "R08 could not start.");
            return (await response.Content.ReadFromJsonAsync<H2PerformanceJob>(Json))!;
        }

        var stopped = await Start(settings with { IdempotencyKey = "r08-cancelled" });
        using var cancel = await client.PostAsync($"{path}/{stopped.Id}/cancel", null);
        Check(cancel.IsSuccessStatusCode && (await Get<H2PerformanceJob>(client, path + "/" + stopped.Id)).Status == "cancelled",
            "R08 cancellation did not persist.");
        var run = await Start(settings);
        Check((await Start(settings)).Id == run.Id, "R08 retry changed job ID.");
        await Error(client, HttpMethod.Post, path, HttpStatusCode.Conflict, settings with { CardWindow = "last5" });
        await Error(client, HttpMethod.Get, $"/api/reports/{run.Id}", HttpStatusCode.NotFound);

        await using var scope = services.CreateAsyncScope();
        Check(await scope.ServiceProvider.GetRequiredService<H2PerformanceAnalysisBuilder>().ProcessNextAsync(default), "R08 worker did not claim run.");
        var job = await Get<H2PerformanceJob>(client, path + "/latest");
        Check(job.Status == "completed" && job.ProcessedSeasons == 4 && job.ReportId == run.Id, "R08 did not publish.");
        var r07 = await Get<H2FoulReport>(client, $"/api/reports/{run.SourceRunId}");
        var report = await Get<H2PerformanceReport>(client, $"/api/reports/{run.Id}");
        Check(report.SourceRunId == r07.Id && report.BaselineRunId == r07.BaselineRunId && report.SnapshotRunId == r07.SnapshotRunId
            && report.SourceInputHash == r07.SourceInputHash && report.SourceTargetHash == r07.SourceTargetHash
            && report.CardWindow == "all" && report.ReportType == "halftime_performance_analysis", "R08 source chain or settings changed.");
        Check(report.Seasons.All(s => s.SourceForecastHash == r07.Seasons.Single(t => t.SeasonEndYear == s.SeasonEndYear).ForecastHash),
            "R08 season source linkage changed.");
        Check(report.Evaluation.GetProperty("playerGames").GetInt32() == r07.Evaluation.GetProperty("playerGames").GetInt32()
            && report.Evaluation.GetProperty("margins").GetArrayLength() > 0 && report.Evaluation.GetProperty("comparisons").GetArrayLength() > 0,
            "R08 evaluation is incomplete.");
        var season = report.Seasons.First(s => s.PlayerGames > 0);
        var players = $"{path}/{run.Id}/players?seasonEndYear={season.SeasonEndYear}";
        var page = await Get<H2MinutesPage<H2PerformancePlayer>>(client, players + "&pageSize=1");
        Check(page.Items.Count == 1 && page.Total == season.PlayerGames && page.Page == 1, "R08 player-game pagination changed.");
        var row = page.Items.Single();
        var detailPath = $"{path}/{run.Id}/seasons/{season.SeasonEndYear}/games/{row.GameId}/players";
        var detail = await Get<H2PerformancePlayerDetail>(client, detailPath + "/" + row.PlayerId);
        Check(detail.Player.GetProperty("playerId").GetInt64() == row.PlayerId && detail.ActualH2Seconds == row.ActualH2Seconds
            && detail.Player.GetProperty("observed").GetArrayLength() == 13 && detail.MetricKeys.Count == 13
            && detail.Player.GetProperty("windows").GetArrayLength() == 4, "R08 drilldown did not load archived counts/windows/target.");
        var searched = await Get<H2MinutesPage<H2PerformancePlayer>>(client, players + $"&search={row.PlayerId}");
        Check(searched.Items.Count > 0 && searched.Items.All(p => p.PlayerId == row.PlayerId), "R08 player-ID search changed.");
        Check((await Get<H2MinutesPage<H2PerformancePlayer>>(client, players + "&page=2147483647")).Items.Count == 0, "R08 high page overflow.");
        await Error(client, HttpMethod.Get, players + "&pageSize=101", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, detailPath + "/-1", HttpStatusCode.NotFound);
        var list = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports?pageSize=100");
        Check(list.Items.Any(r => r.Id == report.Id && r.Title == report.Title) && list.Items.All(r => r.Id != stopped.Id),
            "R08 Reports list does not match publication status.");
    }
}

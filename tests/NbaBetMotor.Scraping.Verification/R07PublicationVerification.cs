using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Infrastructure.H2FoulAnalysis;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyFoulPublication(HttpClient client, IServiceProvider services)
    {
        const string path = "/api/models/h2-minutes/foul-analyses";
        await Error(client, HttpMethod.Get, path + "/latest", HttpStatusCode.NotFound);
        var settings = new H2FoulRequest("r07-default");
        await Error(client, HttpMethod.Post, path, HttpStatusCode.BadRequest, settings with { H1BandMinutes = 7 });

        async Task<H2FoulJob> Start(H2FoulRequest body)
        {
            using var response = await client.PostAsJsonAsync(path, body);
            Check(response.StatusCode == HttpStatusCode.Accepted, "R07 could not start.");
            return (await response.Content.ReadFromJsonAsync<H2FoulJob>(Json))!;
        }

        var stopped = await Start(settings with { IdempotencyKey = "r07-cancelled" });
        using var cancel = await client.PostAsync($"{path}/{stopped.Id}/cancel", null);
        Check(cancel.IsSuccessStatusCode && (await Get<H2FoulJob>(client, path + "/" + stopped.Id)).Status == "cancelled",
            "R07 cancellation did not persist.");
        var run = await Start(settings);
        Check((await Start(settings)).Id == run.Id, "R07 retry changed job ID.");
        await Error(client, HttpMethod.Post, path, HttpStatusCode.Conflict, settings with { H1BandMinutes = 4 });
        await Error(client, HttpMethod.Get, $"/api/reports/{run.Id}", HttpStatusCode.NotFound);

        await using var scope = services.CreateAsyncScope();
        Check(await scope.ServiceProvider.GetRequiredService<H2FoulAnalysisBuilder>().ProcessNextAsync(default), "R07 worker did not claim run.");
        var job = await Get<H2FoulJob>(client, path + "/latest");
        Check(job.Status == "completed" && job.ProcessedSeasons == 4 && job.ReportId == run.Id, "R07 did not publish.");
        var r06 = await Get<H2DeviationReport>(client, $"/api/reports/{run.SourceRunId}");
        var report = await Get<H2FoulReport>(client, $"/api/reports/{run.Id}");
        Check(report.SourceRunId == r06.Id && report.BaselineRunId == r06.SourceRunId && report.SnapshotRunId == r06.SnapshotRunId
            && report.SourceInputHash == r06.SourceInputHash && r06.HistoryWindow == 10 && r06.MinGames == 5
            && report.ReportType == "foul_load_analysis", "R07 must use the pinned default R06 and original R05/R03.");
        Check(report.Seasons.All(s => s.SourceForecastHash == r06.Seasons.Single(t => t.SeasonEndYear == s.SeasonEndYear).ForecastHash),
            "R07 season source linkage changed.");
        Check(report.Evaluation.GetProperty("playerGames").GetInt32() == r06.Evaluation.GetProperty("playerGames").GetInt32()
            && report.Evaluation.GetProperty("margins").GetArrayLength() > 0 &&
            report.Evaluation.GetProperty("comparisons").GetArrayLength() > 0, "R07 evaluations are incomplete.");
        var list = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports?pageSize=100");
        Check(list.Items.Any(r => r.Id == report.Id && r.Title == report.Title) && list.Items.All(r => r.Id != stopped.Id),
            "R07 Reports list does not match publication status.");
    }
}

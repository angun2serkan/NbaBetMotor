using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Infrastructure.H2DeviationAnalysis;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyDeviationPublication(HttpClient client, IServiceProvider services)
    {
        const string path = "/api/models/h2-minutes/deviation-analyses";
        await Error(client, HttpMethod.Get, path + "/latest", HttpStatusCode.NotFound);
        var key = new H2DeviationRequest("r06-default");
        await Error(client, HttpMethod.Post, path, HttpStatusCode.BadRequest, key with { HistoryWindow = 1 });
        async Task<H2DeviationJob> Start(H2DeviationRequest body)
        {
            using var response = await client.PostAsJsonAsync(path, body);
            Check(response.StatusCode == HttpStatusCode.Accepted, "R06 could not start.");
            return (await response.Content.ReadFromJsonAsync<H2DeviationJob>(Json))!;
        }
        var cancelled = await Start(key with { IdempotencyKey = "r06-cancel" });
        using var stop = await client.PostAsync($"{path}/{cancelled.Id}/cancel", null);
        Check(stop.IsSuccessStatusCode, "R06 cancellation failed.");
        var run = await Start(key);
        Check((await Start(key)).Id == run.Id, "R06 idempotent retry created a second run.");
        await Error(client, HttpMethod.Post, path, HttpStatusCode.Conflict, key with { MinGames = 3 });
        await Error(client, HttpMethod.Get, $"/api/reports/{run.Id}", HttpStatusCode.NotFound);

        await using var scope = services.CreateAsyncScope();
        Check(await scope.ServiceProvider.GetRequiredService<H2DeviationAnalysisBuilder>().ProcessNextAsync(default), "R06 worker did not claim run.");
        var job = await Get<H2DeviationJob>(client, path + "/latest");
        Check(job.Status == "completed" && job.ProcessedSeasons == 4 && job.ReportId == run.Id &&
            job.MarginReportId != null && job.MarginReportId != run.Id, "R06 did not publish two reports.");
        var trend = await Get<H2TrendReport>(client, $"/api/reports/{job.SourceRunId}");
        var main = await Get<H2DeviationReport>(client, $"/api/reports/{job.ReportId}");
        var margin = await Get<H2DeviationReport>(client, $"/api/reports/{job.MarginReportId}");
        Check(main.SourceRunId == trend.Id && margin.SourceRunId == trend.Id && main.SnapshotRunId == trend.SourceRunId
            && trend.PeerWeight == 5 && trend.MinGames == 5 && trend.ToleranceSeconds == 60
            && main.ReportType == "h1_deviation_analysis" && margin.ReportType == "halftime_margin_audit", "R06 selected wrong source/settings or report type.");
        Check(main.Seasons.All(s => s.SourceForecastHash == trend.Seasons.Single(t => t.SeasonEndYear == s.SeasonEndYear).ForecastHash)
            && main.Seasons.Select(s => s.ForecastHash).SequenceEqual(margin.Seasons.Select(s => s.ForecastHash)),
            "R06 reports must share their archived forecasts and R05 parent.");
        var season = main.Seasons.Single(s => s.SeasonEndYear == 2025);
        Check(season.PlayerGames == trend.Seasons.Single(s => s.SeasonEndYear == 2025).PlayerGames
            && season.Evaluation.GetProperty("groups").GetArrayLength() > 0
            && margin.Evaluation.GetProperty("margins").GetArrayLength() > 0, "R06 has no archived evaluation.");
        var list = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports?pageSize=100");
        Check(list.Items.Any(x => x.Id == main.Id && x.Title == main.Title) && list.Items.Any(x => x.Id == margin.Id && x.Title == margin.Title)
            && list.Items.All(x => x.Id != cancelled.Id), "R06 reports missing from the archive list.");
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Infrastructure.H2TrendAnalysis;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyTrendPublication(HttpClient client, IServiceProvider services, string connection)
    {
        const string path = "/api/models/h2-minutes/trend-analyses";
        await Error(client, HttpMethod.Get, path + "/latest", HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Post, path, HttpStatusCode.BadRequest, new H2TrendRequest("invalid-r05", PeerWeight: 0));
        var key = new H2TrendRequest("r05-default");
        async Task<H2TrendJob> Start(H2TrendRequest request)
        {
            using var response = await client.PostAsJsonAsync(path, request);
            Check(response.StatusCode == HttpStatusCode.Accepted, "R05 run could not be started.");
            return (await response.Content.ReadFromJsonAsync<H2TrendJob>(Json))!;
        }
        var cancelled = await Start(key with { IdempotencyKey = "cancel-r05" });
        using var cancel = await client.PostAsync($"{path}/{cancelled.Id}/cancel", null);
        Check(cancel.IsSuccessStatusCode, "Cancellation failed.");
        await Error(client, HttpMethod.Get, $"/api/reports/{cancelled.Id}", HttpStatusCode.NotFound);
        var job = await Start(key);
        Check((await Start(key)).Id == job.Id, "Retry created a duplicate R05 run.");
        await Error(client, HttpMethod.Post, path, HttpStatusCode.Conflict, key with { PeerWeight = 8 });
        await Error(client, HttpMethod.Get, $"/api/reports/{job.Id}", HttpStatusCode.NotFound);
        await using var scope = services.CreateAsyncScope();
        Check(await scope.ServiceProvider.GetRequiredService<H2TrendAnalysisBuilder>().ProcessNextAsync(default), "R05 worker did not claim the run.");
        var report = await Get<H2TrendReport>(client, $"/api/reports/{job.Id}");
        var result = await Get<H2TrendJob>(client, path + "/latest");
        Check(result.ReportId == job.Id && result.Status == "completed" && result.ProcessedSeasons == 4
            && report.SourceRunId == job.SourceRunId && report.ReportType == "trend_analysis", "R05 publication lost its source or season checkpoints.");
        var season = report.Seasons.Single(s => s.SeasonEndYear == 2025);
        var score = season.Evaluation.Deserialize<R05MetricsSummary>(Json)!;
        // The corrected fixture contains 7 games. H2 is 480 in game 1, 600 in games 2–6 and 720 in game 7.
        // Rolling last-five errors in games 2–7 are 120, 60, 40, 30, 24 and 120 seconds.
        var recent = score.Methods.Single(m => m.Method == "recent");
        Check(score.Games == 7 && score.ValidTargets == 7 && recent.Scored == 6 &&
            Math.Abs(recent.MaeSeconds!.Value - 394.0/6) < 0.00001, "R05 chronological recent-history MAE diverged.");
        Check(report.Seasons.Single(s => s.SeasonEndYear == 2026).PlayerGames == 0 && season.ForecastHash.Length == 64,
            "Empty seasons and forecast identities must remain visible.");
        var games = await Get<H2MinutesPage<H2RoleMatch>>(client, $"{path}/{job.Id}/games?seasonEndYear=2025&pageSize=2");
        Check(games.Total == 7 && games.Items.Count == 2, "R05 game filters or pagination changed.");
        await using var db = Context(connection);
        var id = await db.Players.Where(p => p.FullName == "Role fixture player").Select(p => p.PlayerId).SingleAsync();
        var detail = await Get<JsonElement>(client, $"{path}/{job.Id}/games/{games.Items[0].GameId}/players/{id}");
        Check(detail.GetProperty("actualH2Seconds").GetInt32() == 720 && detail.GetProperty("player").GetProperty("recentSeconds").GetDouble() == 600,
            "R05 player detail differs from saved evaluation.");
        var list = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports?pageSize=100");
        Check(list.Items.Any(r => r.Id == job.Id && r.Title == report.Title) && list.Items.All(r => r.Id != cancelled.Id), "R05 archive list invalid.");

        var sourceDataCount = await db.H2RoleSeasonData.CountAsync();
        var alternate = await Start(key with { IdempotencyKey = "r05-alternate", MinGames = 1, PeerWeight = 2 });
        Check(await scope.ServiceProvider.GetRequiredService<H2TrendAnalysisBuilder>().ProcessNextAsync(default), "R05 alternate settings were not run.");
        var altReport = await Get<H2TrendReport>(client, $"/api/reports/{alternate.Id}");
        var altSeason = altReport.Seasons.Single(s => s.SeasonEndYear == 2025);
        Check(alternate.Id != report.Id && altReport.SourceRunId == report.SourceRunId && altReport.MinGames == 1
            && altReport.PeerWeight == 2 && altSeason.DataHash == season.DataHash && altSeason.ForecastHash != season.ForecastHash
            && await db.H2RoleSeasonData.CountAsync() == sourceDataCount, "Alternative R05 settings must share source archives and own their forecasts.");
        var playerPath = $"/games/{games.Items[0].GameId}/players/{id}";
        await Get<JsonElement>(client, path + "/" + alternate.Id + playerPath);
        var original = await Get<JsonElement>(client, path + "/" + job.Id + playerPath);
        var originalReport = await Get<H2TrendReport>(client, $"/api/reports/{job.Id}");
        Check(original.GetRawText() == detail.GetRawText() && originalReport.Seasons.Single(s => s.SeasonEndYear == 2025).ForecastHash == season.ForecastHash,
            "Switching runs corrupted the original forecast or player detail.");
    }
}

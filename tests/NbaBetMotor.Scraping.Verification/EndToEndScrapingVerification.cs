using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Infrastructure;
using Npgsql;

/// <summary>Actual parsers, workflow, storage and HTTP API, with synthetic source HTML in an isolated database.</summary>
internal static class EndToEndScrapingVerification
{
    public static async Task RunAsync(string connectionString)
    {
        if (new NpgsqlConnectionStringBuilder(connectionString).Database?.StartsWith("nba_scrape_workflow_test_") != true)
            throw new InvalidOperationException("Only the isolated test database is allowed.");
        var rawDirectory = Path.Combine(Path.GetTempPath(), "nba-parser-workflow-" + Guid.NewGuid().ToString("N"));
        try
        {
            var source = new FixtureSource();
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:NbaBetMotor"] = connectionString,
                ["Scraping:RawHtmlDirectory"] = rawDirectory
            });
            builder.Services.AddInfrastructure(builder.Configuration);
            builder.Services.AddApplication();
            builder.Services.AddSingleton<IBasketballReferenceClient>(source);
            builder.Services.AddSingleton<ScrapeJobCoordinator>();
            builder.Services.AddHostedService(provider => provider.GetRequiredService<ScrapeJobCoordinator>());
            builder.Services.AddControllers().AddApplicationPart(typeof(ScrapingController).Assembly);
            builder.Services.AddCors(options => options.AddPolicy("ReactUi", policy =>
                policy.WithOrigins("http://localhost:5173").WithMethods("GET", "POST").AllowAnyHeader()));
            await using var app = builder.Build();
            app.UseMiddleware<ApiExceptionMiddleware>();
            app.UseCors("ReactUi");
            app.MapControllers();
            await app.StartAsync();
            var jobs = app.Services.GetRequiredService<ScrapeJobCoordinator>();
            await WaitAsync(() => Task.FromResult(jobs.IsReady));
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(10) };
            using (var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/scraping/runs"))
            {
                preflight.Headers.Add("Origin", "http://localhost:5173");
                preflight.Headers.Add("Access-Control-Request-Method", "POST");
                preflight.Headers.Add("Access-Control-Request-Headers", "content-type");
                using var cors = await client.SendAsync(preflight);
                Check(cors.StatusCode == HttpStatusCode.NoContent && cors.Headers.TryGetValues("Access-Control-Allow-Origin", out var origins)
                    && origins.Single() == "http://localhost:5173", "React development origin failed CORS preflight.");
            }
            using (var foreign = new HttpRequestMessage(HttpMethod.Options, "/api/scraping/runs"))
            {
                foreign.Headers.Add("Origin", "https://foreign.example");
                foreign.Headers.Add("Access-Control-Request-Method", "POST");
                using var cors = await client.SendAsync(foreign);
                Check(!cors.Headers.Contains("Access-Control-Allow-Origin"), "CORS accepted an unconfigured origin.");
            }

            var firstRun = await RunAsync(client, "succeeded", imported: 1, skipped: 0, failed: 0);
            Check(source.Paths.Count == 3 && source.Paths.Count(path => path.Contains("boxscores")) == 1,
                "Monthly duplicate schedule discovery requested the same game twice.");
            using var list = await client.GetFromJsonAsync<JsonDocument>("/api/games?seasonEndYear=2026&fromDate=2025-10-21&toDate=2025-10-21");
            var gameRow = list!.RootElement.EnumerateArray().Single(row => row.GetProperty("brefGameId").GetString() == "202510210OKC");
            var gameId = gameRow.GetProperty("gameId").GetInt64();
            Check(gameRow.GetProperty("awayScore").GetInt32() == 124 && gameRow.GetProperty("homeScore").GetInt32() == 125,
                "The imported final scores were not readable through the API.");
            using var full = await client.GetFromJsonAsync<JsonDocument>($"/api/games/{gameId}");
            Check(full!.RootElement.GetProperty("scopeLabel").GetString() == "GAME"
                && full.RootElement.GetProperty("scopes").GetArrayLength() == 7
                && full.RootElement.GetProperty("players").GetArrayLength() == 8,
                "Full-game, overtime or roster data was missing from the API.");
            Check(full.RootElement.GetProperty("players").EnumerateArray().Single(player => player.GetProperty("brefPlayerId").GetString() == "notplayed01")
                .GetProperty("basic").ValueKind == JsonValueKind.Null, "DNP was exposed as fabricated numeric statistics.");
            using var quarter = await client.GetFromJsonAsync<JsonDocument>($"/api/games/{gameId}?scopeNo=1");
            Check(quarter!.RootElement.GetProperty("scopeLabel").GetString() == "Q1"
                && quarter.RootElement.GetProperty("teams").EnumerateArray().Single(team => team.GetProperty("brefCode").GetString() == "HOU")
                    .GetProperty("basic").GetProperty("pts").GetInt32() == 30, "Quarter data could not be selected through the API.");
            using var overtime = await client.GetFromJsonAsync<JsonDocument>($"/api/games/{gameId}?scopeNo=6");
            Check(overtime!.RootElement.GetProperty("scopeLabel").GetString() == "OT2", "Overtime selection failed.");
            using var absent = await client.GetAsync($"/api/games/{gameId}?scopeNo=7");
            Check(absent.StatusCode == HttpStatusCode.NotFound, "A nonexistent overtime returned fabricated data.");

            var againRun = await RunAsync(client, "succeeded", 1, 0, 0);
            using var repeated = await client.GetFromJsonAsync<JsonDocument>("/api/games?seasonEndYear=2026&fromDate=2025-10-21&toDate=2025-10-21");
            Check(repeated!.RootElement.EnumerateArray().Count(row => row.GetProperty("brefGameId").GetString() == "202510210OKC") == 1
                && repeated.RootElement.EnumerateArray().Single(row => row.GetProperty("brefGameId").GetString() == "202510210OKC").GetProperty("gameId").GetInt64() == gameId,
                "Re-scraping changed or duplicated the internal game identity.");
            source.Mode = SourceMode.MissingQuarter;
            var missingRun = await RunAsync(client, "succeeded", 1, 0, 0);
            using var missing = await client.GetFromJsonAsync<JsonDocument>($"/api/games/{gameId}?scopeNo=3");
            var coverage = missing!.RootElement.GetProperty("coverage").EnumerateArray().Single(row => row.GetProperty("dataset").GetString() == "team_basic"
                && row.GetProperty("teamSeasonId").GetInt64() == missing.RootElement.GetProperty("teams").EnumerateArray()
                    .Single(team => team.GetProperty("brefCode").GetString() == "HOU").GetProperty("teamSeasonId").GetInt64());
            Check(coverage.GetProperty("state").GetString() == "unavailable"
                && missing.RootElement.GetProperty("teams").EnumerateArray().Single(team => team.GetProperty("brefCode").GetString() == "HOU")
                    .GetProperty("basic").GetProperty("pts").GetInt32() == 22,
                "A missing quarter erased the earlier successful facts or hid unavailable coverage.");
            var beforeFailure = await client.GetStringAsync($"/api/games/{gameId}");
            source.Mode = SourceMode.Malformed;
            await RunAsync(client, "failed", 0, 0, 1);
            Check(await client.GetStringAsync($"/api/games/{gameId}") == beforeFailure,
                "Malformed source data changed a previously validated final game.");
            source.Mode = SourceMode.CupFinal;
            await RunAsync(client, "succeeded", 0, 1, 0);
            Check(await client.GetStringAsync($"/api/games/{gameId}") == beforeFailure, "The NBA Cup final was imported as a regular-season game.");
            source.Mode = SourceMode.Playoffs;
            await RunAsync(client, "succeeded", 0, 1, 0);
            Check(await client.GetStringAsync($"/api/games/{gameId}") == beforeFailure, "A playoff was imported as a regular-season game.");
            source.Mode = SourceMode.Blocked;
            var blockedRun = await RunAsync(client, "failed", 0, 0, 1);
            using var blocked = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{blockedRun}");
            Check(blocked!.RootElement.GetProperty("sourceSnapshots").EnumerateArray().Any(snapshot => snapshot.GetProperty("httpStatus").GetInt32() == 403),
                "The blocked source status was not queryable by the UI.");
            source.Mode = SourceMode.Good;
            source.Paths.Clear();
            await RunAsync(client, "succeeded", 0, 1, 0, date: "2025-10-22");
            Check(source.Paths.All(path => !path.Contains("boxscores")), "A pending game triggered a box-score request or an import.");
            source.Mode = SourceMode.Mixed;
            await RunAsync(client, "partial", 1, 0, 1, date: "2025-10-21", toDate: "2025-10-22");
            using var badSecond = await client.GetFromJsonAsync<JsonDocument>("/api/games?seasonEndYear=2026&fromDate=2025-10-22&toDate=2025-10-22");
            Check(badSecond!.RootElement.GetArrayLength() == 0, "The malformed second game created schedule/dimension facts before preflight validation.");
            await app.StopAsync();
            Console.WriteLine("End-to-end parser/workflow/API verification passed: daily range, deduplication, re-import, quarters/overtime, missing data, rollback, postseason/Cup exclusion, source block and CORS. Synthetic source HTML only.");
        }
        finally { if (Directory.Exists(rawDirectory)) Directory.Delete(rawDirectory, recursive: true); }
    }

    private static async Task<long> RunAsync(HttpClient client, string status, int imported, int skipped, int failed,
        string date = "2025-10-21", string? toDate = null)
    {
        using var response = await client.PostAsJsonAsync("/api/scraping/runs", new
            { seasonEndYear = 2026, mode = toDate is null ? "daily" : "manual", fromDate = date, toDate = toDate ?? date });
        Check(response.StatusCode == HttpStatusCode.Accepted, "The actual scrape workflow was not accepted by the API.");
        using var accepted = await response.Content.ReadFromJsonAsync<JsonDocument>();
        var runId = accepted!.RootElement.GetProperty("runId").GetInt64();
        await WaitAsync(async () =>
        {
            using var json = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{runId}");
            var run = json!.RootElement.GetProperty("run");
            if (run.GetProperty("status").GetString() == "running" || run.GetProperty("executionState").GetString() != "finished") return false;
            var progress = run.GetProperty("progress");
            Check(run.GetProperty("status").GetString() == status && progress.GetProperty("importedGames").GetInt32() == imported
                && progress.GetProperty("skippedGames").GetInt32() == skipped && progress.GetProperty("failedGames").GetInt32() == failed,
                $"Unexpected actual workflow outcome for run {runId}: {run.GetProperty("status").GetString()}; {run.GetProperty("errorText")}. Expected {status}.");
            return true;
        });
        return runId;
    }
    private static async Task WaitAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!await condition()) await Task.Delay(20, timeout.Token);
    }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
    private enum SourceMode { Good, MissingQuarter, Malformed, CupFinal, Playoffs, Blocked, Mixed }
    private sealed class FixtureSource : IBasketballReferenceClient
    {
        public SourceMode Mode { get; set; }
        public List<string> Paths { get; } = [];
        public Task<FetchedDocument> FetchAsync(Uri url, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Paths.Add(url.AbsolutePath);
            if (url.AbsolutePath.StartsWith("/leagues/", StringComparison.Ordinal))
                return Task.FromResult(new FetchedDocument(url, 200, Encoding.UTF8.GetBytes(Schedule(Mode == SourceMode.Mixed)), null));
            if (Mode == SourceMode.Blocked)
                return Task.FromResult(new FetchedDocument(url, 403, Encoding.UTF8.GetBytes("<html>Source blocked</html>"), "Source access blocked."));
            var html = BoxScoreParserVerification.Fixture(omitQuarter: Mode == SourceMode.MissingQuarter);
            if (Mode == SourceMode.Mixed && url.AbsolutePath.Contains("202510220OKC"))
                html = html.Replace("202510210OKC", "202510220OKC").Replace("October 21, 2025", "October 22, 2025").Replace("data-stat='T'>124", "data-stat='T'>123");
            else if (Mode == SourceMode.Malformed) html = html.Replace("data-stat='T'>124", "data-stat='T'>123");
            else if (Mode == SourceMode.CupFinal) html = html.Replace("Houston Rockets at", "2025 NBA Cup Final: Houston Rockets at");
            else if (Mode == SourceMode.Playoffs) html = html.Replace("Houston Rockets at", "2026 NBA Finals Game 1: Houston Rockets at");
            return Task.FromResult(new FetchedDocument(url, 200, Encoding.UTF8.GetBytes(html), null));
        }
        private static string Schedule(bool secondFinal)
        {
            var rows = new StringBuilder();
            foreach (var day in new[] { 21, 22 })
            {
                var final = day == 21 || secondFinal;
                rows.Append($"<tr><th data-stat='date_game' csk='2025-10-{day}'>October {day}, 2025</th><td data-stat='game_start_time'>7:30p</td><td data-stat='visitor_team_name'><a href='/teams/HOU/2026.html'>Houston Rockets</a></td><td data-stat='visitor_pts'>{(final ? "124" : "")}</td><td data-stat='home_team_name'><a href='/teams/OKC/2026.html'>Oklahoma City Thunder</a></td><td data-stat='home_pts'>{(final ? "125" : "")}</td><td data-stat='box_score_text'>{(final ? $"<a href='/boxscores/202510{day}0OKC.html'>Box Score</a>" : "")}</td><td data-stat='overtimes'>{(final ? "2OT" : "")}</td><td data-stat='arena_name'>Paycom Center</td></tr>");
            }
            return $"<html><body><a href='/leagues/NBA_2026_games-october.html'>October</a><table id='schedule'><tbody>{rows}</tbody></table></body></html>";
        }
    }
}

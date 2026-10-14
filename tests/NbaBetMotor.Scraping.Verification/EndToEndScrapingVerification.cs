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
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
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

            var firstRun = await RunAsync(client, "succeeded", imported: 1, skipped: 0, failed: 0, forceRefresh: false);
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
            source.Mode = SourceMode.Anomalous;
            var warningRun = await RunAsync(client, "succeeded", 1, 0, 0);
            using (var warned = await client.GetFromJsonAsync<JsonDocument>($"/api/games/{gameId}"))
            {
                Check(warned!.RootElement.GetProperty("warnings").GetArrayLength() == 2
                    && warned.RootElement.GetProperty("warnings")[0].GetProperty("rawValue").GetString() == "-505.3",
                    "Source anomalies were not persisted and returned by the game API.");
                var warnedPlayer = warned.RootElement.GetProperty("players").EnumerateArray().Single(x => x.GetProperty("brefPlayerId").GetString() == "visitor01");
                Check(warnedPlayer.GetProperty("advanced").GetProperty("astRatio").ValueKind == JsonValueKind.Null
                    && warnedPlayer.GetProperty("basic").GetProperty("ast").GetInt32() == 7,
                    "A rejected advanced percentage erased valid basic facts or became a synthetic zero.");
            }
            using (var warnedRows = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{warningRun}/games?group=saved"))
                Check(warnedRows!.RootElement.GetProperty("items").GetArrayLength() == 1, "A warning incorrectly marked the game as failed.");
            using (var otherScope = await client.GetFromJsonAsync<JsonDocument>($"/api/games/{gameId}?scopeNo=1"))
                Check(otherScope!.RootElement.GetProperty("warnings").GetArrayLength() == 0, "Warning leaked to another period.");
            source.Paths.Clear();
            await RunAsync(client, "succeeded", 0, 1, 0, forceRefresh: false);
            Check(source.Paths.All(path => !path.Contains("boxscores")), "A known source anomaly caused endless automatic re-scraping.");
            source.Mode = SourceMode.Good;
            await RunAsync(client, "succeeded", 1, 0, 0);
            using (var repaired = await client.GetFromJsonAsync<JsonDocument>($"/api/games/{gameId}"))
                Check(repaired!.RootElement.GetProperty("warnings").GetArrayLength() == 0, "Corrected source still showed an obsolete warning.");
            source.Mode = SourceMode.NegativeTotal;
            await RunAsync(client, "succeeded", 1, 0, 0);
            using (var badTotal = await client.GetFromJsonAsync<JsonDocument>($"/api/games/{gameId}"))
            {
                var team = badTotal!.RootElement.GetProperty("teams").EnumerateArray().Single(x => x.GetProperty("brefCode").GetString() == "HOU");
                Check(team.GetProperty("reportedScore").GetInt32() == 124 && team.GetProperty("basic").GetProperty("pts").ValueKind == JsonValueKind.Null
                    && badTotal.RootElement.GetProperty("warnings")[0].GetProperty("rawValue").GetString() == "-1",
                    "An invalid basic points field changed the authoritative line-score result.");
            }
            source.Paths.Clear();
            await RunAsync(client, "succeeded", 0, 1, 0, forceRefresh: false);
            Check(source.Paths.All(path => !path.Contains("boxscores")), "An explicitly warned null points field caused endless re-fetches.");
            source.Mode = SourceMode.Good;
            await RunAsync(client, "succeeded", 1, 0, 0);
            using var absent = await client.GetAsync($"/api/games/{gameId}?scopeNo=7");
            Check(absent.StatusCode == HttpStatusCode.NotFound, "A nonexistent overtime returned fabricated data.");

            source.Paths.Clear();
            var againRun = await RunAsync(client, "succeeded", 0, 1, 0, forceRefresh: false);
            Check(source.Paths.All(path => !path.Contains("boxscores")), "A complete stored game sent a duplicate box-score request.");
            using (var tracked = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{againRun}/games?group=saved"))
                Check(tracked!.RootElement.GetProperty("items").GetArrayLength() == 1 && tracked.RootElement.GetProperty("items")[0].GetProperty("status").GetString() == "already_saved",
                    "An already-stored game was missing from the saved radio filter.");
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
            source.Mode = SourceMode.Good;
            source.Paths.Clear();
            await RunAsync(client, "succeeded", 1, 0, 0, forceRefresh: false);
            Check(source.Paths.Count(path => path.Contains("boxscores")) == 1, "An incomplete quarter dataset incorrectly skipped its source request.");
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
            var mixedRun = await RunAsync(client, "partial", 1, 0, 1, date: "2025-10-21", toDate: "2025-10-22");
            using var badSecond = await client.GetFromJsonAsync<JsonDocument>("/api/games?seasonEndYear=2026&fromDate=2025-10-22&toDate=2025-10-22");
            Check(badSecond!.RootElement.GetArrayLength() == 0, "The malformed second game created schedule/dimension facts before preflight validation.");
            using (var failedList = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{mixedRun}/games?group=unsaved"))
                Check(failedList!.RootElement.GetProperty("items").GetArrayLength() == 1 && failedList.RootElement.GetProperty("items")[0].GetProperty("errorText").GetString()!.Length > 0,
                    "The failed game and its parser error were not durably listed.");
            source.SecondFinal = true; source.Mode = SourceMode.Good; source.Paths.Clear();
            using (var retry = await client.PostAsJsonAsync($"/api/scraping/runs/{mixedRun}/retry", new { gameKey = "202510220OKC" }))
            {
                Check(retry.StatusCode == HttpStatusCode.Accepted, "A single failed-game retry was not accepted.");
                using var acceptedRetry = await retry.Content.ReadFromJsonAsync<JsonDocument>();
                var retryId = acceptedRetry!.RootElement.GetProperty("runId").GetInt64();
                await WaitAsync(async () =>
                {
                    using var state = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{retryId}");
                    var run = state!.RootElement.GetProperty("run");
                    if (run.GetProperty("executionState").GetString() != "finished") return false;
                    Check(run.GetProperty("status").GetString() == "succeeded" && run.GetProperty("parentRunId").GetInt64() == mixedRun,
                        "The targeted retry failed or lost its parent history.");
                    return true;
                });
                Check(source.Paths.Count(path => path.Contains("boxscores")) == 1 && source.Paths.Any(path => path.Contains("202510220OKC")),
                    "A one-game retry fetched unrelated games.");
            }
            source.Mode=SourceMode.Hold;
            using (var started=await client.PostAsJsonAsync("/api/scraping/runs",new { seasonEndYear=2026,mode="daily",fromDate="2025-10-21",toDate="2025-10-21",forceRefresh=true }))
            {
                using var accepted=await started.Content.ReadFromJsonAsync<JsonDocument>();
                var cancelledId=accepted!.RootElement.GetProperty("runId").GetInt64();
                await source.HoldStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                using var cancellation=await client.PostAsync($"/api/scraping/runs/{cancelledId}/cancel",null);
                Check(cancellation.StatusCode==HttpStatusCode.Accepted,"A processing tracked game could not be cancelled.");
                await WaitAsync(async ()=>
                {
                    using var state=await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{cancelledId}");
                    var run=state!.RootElement.GetProperty("run");
                    if (run.GetProperty("executionState").GetString()!="finished") return false;
                    Check(run.GetProperty("progress").GetProperty("failedGames").GetInt32()==0,
                        "Cancelling a tracked game fabricated a failed-game count.");
                    return true;
                });
                using var rows=await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{cancelledId}/games?group=unsaved");
                Check(rows!.RootElement.GetProperty("items")[0].GetProperty("status").GetString()=="interrupted",
                    "The cancelled processing game was not retained as interrupted.");
            }
            source.Mode=SourceMode.Good;
            // Persist more than the former five-error summary limit and query with a new scope/HTTP request.
            long manyFailuresId;
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var ctx = await scope.ServiceProvider.GetRequiredService<IScrapeRunService>().StartAsync(new ScrapeRequest { SeasonEndYear = 2026 });
                manyFailuresId = ctx.RunId;
                var repo = scope.ServiceProvider.GetRequiredService<IScrapeRunGameRepository>();
                var failures = Enumerable.Range(23, 7).Select(day => new ScrapeRunGame
                {
                    RunId = ctx.RunId,
                    GameKey = $"202510{day}0OKC",
                    BrefGameId = $"202510{day}0OKC",
                    GameDate = new DateOnly(2025, 10, day),
                    AwayTeam = "Houston Rockets",
                    HomeTeam = "Oklahoma City Thunder",
                    AwayBrefCode = "HOU",
                    HomeBrefCode = "OKC",
                    Status = ScrapeGameStatuses.Failed,
                    ErrorText = $"Fixture failure {day}"
                }).ToArray();
                await repo.RegisterAsync(failures);
                await scope.ServiceProvider.GetRequiredService<IScrapeRunService>().CompleteAsync(ctx, new ScrapeRunOutcome(0, 0, 7, "First five only"));
            }
            using (var errors = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{manyFailuresId}/games?group=unsaved&pageSize=3&page=3"))
                Check(errors!.RootElement.GetProperty("total").GetInt32() == 7 && errors.RootElement.GetProperty("items").GetArrayLength() == 1 &&
                    errors.RootElement.GetProperty("items")[0].GetProperty("errorText").GetString() == "Fixture failure 29",
                    "All seven errors must survive paging, without the old five-error truncation.");
            using (var persisted = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{manyFailuresId}"))
                Check(persisted!.RootElement.GetProperty("run").GetProperty("progress").GetProperty("failedGames").GetInt32() == 7 &&
                    persisted.RootElement.GetProperty("run").GetProperty("seasonEndYear").GetInt32() == 2026,
                    "Persisted progress and season metadata were not reconstructed without an in-memory job.");
            using (var invalidPage = await client.GetAsync($"/api/scraping/runs/{manyFailuresId}/games?page=0"))
                Check(invalidPage.StatusCode == HttpStatusCode.BadRequest, "Invalid game pagination was accepted.");
            // Bulk retry targets remain visible even if the current schedule no longer contains them.
            using (var retry = await client.PostAsJsonAsync($"/api/scraping/runs/{manyFailuresId}/retry", new { gameKey = (string?)null }))
            {
                Check(retry.StatusCode == HttpStatusCode.Accepted, "Bulk retry was not accepted.");
                using var accepted = await retry.Content.ReadFromJsonAsync<JsonDocument>();
                var id = accepted!.RootElement.GetProperty("runId").GetInt64();
                await WaitAsync(async () => { using var status = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{id}"); return status!.RootElement.GetProperty("run").GetProperty("executionState").GetString() == "finished"; });
                using var rows = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{id}/games?group=unsaved");
                Check(rows!.RootElement.GetProperty("total").GetInt32() == 7, "Unmatched retry targets disappeared from history.");
            }
            long legacyId;
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var legacyRuns = scope.ServiceProvider.GetRequiredService<IScrapeRunRepository>();
                var legacy = await legacyRuns.AddAsync(new ScrapeRun { Mode = ScrapeRunModes.Daily, ParserVersion = "legacy" });
                legacyId = legacy.RunId; legacy.Status = ScrapeRunStatuses.Failed; legacy.FinishedAt = legacy.StartedAt;
                legacy.ErrorText = "202510210OKC: legacy parser failure.";
                await legacyRuns.UpdateAsync(legacy);
                var raw = await scope.ServiceProvider.GetRequiredService<IRawHtmlStore>().SaveAsync(Encoding.UTF8.GetBytes(FixtureSource.Schedule(false)));
                var sourceRepo = scope.ServiceProvider.GetRequiredService<ISourceSnapshotRepository>();
                await sourceRepo.AddAsync(new SourceSnapshot
                {
                    RunId = legacyId,
                    Url = "https://www.basketball-reference.com/leagues/NBA_2026_games.html",
                    HttpStatus = 200,
                    RawHtmlPath = raw.Path,
                    BodySha256 = raw.Sha256,
                    ParserVersion = "legacy"
                });
                await sourceRepo.AddAsync(new SourceSnapshot
                {
                    RunId = legacyId,
                    Url = "https://www.basketball-reference.com/boxscores/202510210OKC.html",
                    HttpStatus = 200,
                    RawHtmlPath = raw.Path,
                    BodySha256 = raw.Sha256,
                    ParserVersion = "legacy"
                });
                var calls = source.Paths.Count;
                await scope.ServiceProvider.GetRequiredService<IScrapeTrackingService>().BackfillHistoryAsync();
                Check(source.Paths.Count == calls, "Restoring legacy history sent source HTTP requests.");
            }
            using (var legacy = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{legacyId}"))
                Check(legacy!.RootElement.GetProperty("run").GetProperty("historyInferred").GetBoolean() &&
                    legacy.RootElement.GetProperty("run").GetProperty("fromDate").GetString() == "2025-10-21",
                    "Legacy history must label inferred request bounds instead of claiming original scope.");
            using (var legacy = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{legacyId}/games?group=unsaved"))
                Check(legacy!.RootElement.GetProperty("total").GetInt32() == 1 &&
                    legacy.RootElement.GetProperty("items")[0].GetProperty("errorText").GetString() == "202510210OKC: legacy parser failure.",
                    "Restoring legacy history lost its recorded error or expanded a daily request to the whole season.");
            await using (var scope = app.Services.CreateAsyncScope())
            {
                var repo = scope.ServiceProvider.GetRequiredService<IScrapeRunRepository>();
                var legacy = await repo.AddAsync(new ScrapeRun { Mode = ScrapeRunModes.Historical, ParserVersion = "legacy", SeasonEndYear = 2026, HistoryInferred = true });
                legacy.Status = ScrapeRunStatuses.Failed; legacy.ErrorText = "Scrape cancelled."; legacy.FinishedAt = legacy.StartedAt;
                await repo.UpdateAsync(legacy);
                await scope.ServiceProvider.GetRequiredService<ISourceSnapshotRepository>().AddAsync(new SourceSnapshot
                { RunId = legacy.RunId, Url = "https://www.basketball-reference.com/boxscores/202510210OKC.html", HttpStatus = 200, ParserVersion = "legacy" });
                var tracking = scope.ServiceProvider.GetRequiredService<IScrapeRunGameRepository>();
                await tracking.RegisterAsync([new ScrapeRunGame
                {
                    RunId = legacy.RunId,
                    GameKey = "202510210OKC",
                    GameDate = new DateOnly(2025, 10, 21),
                    AwayTeam = "Houston",
                    HomeTeam = "Oklahoma City",
                    AwayBrefCode = "HOU",
                    HomeBrefCode = "OKC",
                    Status = ScrapeGameStatuses.Failed,
                    ErrorText = "Legacy import did not complete; the exact error was not persisted."
                }]);
                await scope.ServiceProvider.GetRequiredService<IScrapeTrackingService>().BackfillHistoryAsync();
                var history = await tracking.GetByRunAsync(legacy.RunId);
                Check(history.Single().Status == ScrapeGameStatuses.Interrupted, "A cancelled legacy run's last unresolved game was mislabeled as a confirmed error.");
            }
            await app.StopAsync();
            Console.WriteLine("End-to-end parser/workflow/API verification passed: daily range, deduplication, skip-before-fetch, incomplete-quarter retry, targeted/bulk retry, persistent paging/errors/progress, legacy backfill, re-import, quarters/overtime, rollback, postseason/Cup exclusion, source block and CORS. Synthetic source HTML only.");
        }
        finally { if (Directory.Exists(rawDirectory)) Directory.Delete(rawDirectory, recursive: true); }
    }

    private static async Task<long> RunAsync(HttpClient client, string status, int imported, int skipped, int failed,
        string date = "2025-10-21", string? toDate = null, bool forceRefresh = true)
    {
        using var response = await client.PostAsJsonAsync("/api/scraping/runs", new
        { seasonEndYear = 2026, mode = toDate is null ? "daily" : "manual", fromDate = date, toDate = toDate ?? date, forceRefresh });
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
    private enum SourceMode { NegativeTotal, Anomalous, Good, MissingQuarter, Malformed, CupFinal, Playoffs, Blocked, Mixed, Hold }
    private sealed class FixtureSource : IBasketballReferenceClient
    {
        public SourceMode Mode { get; set; }
        public bool SecondFinal { get; set; }
        public TaskCompletionSource HoldStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> Paths { get; } = [];
        public Task<FetchedDocument> FetchAsync(Uri url, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Paths.Add(url.AbsolutePath);
            if (url.AbsolutePath.StartsWith("/leagues/", StringComparison.Ordinal))
                return Task.FromResult(new FetchedDocument(url, 200, Encoding.UTF8.GetBytes(Schedule(Mode == SourceMode.Mixed || SecondFinal)), null));
            if (Mode == SourceMode.Hold) return HoldAsync(cancellationToken);
            if (Mode == SourceMode.Blocked)
                return Task.FromResult(new FetchedDocument(url, 403, Encoding.UTF8.GetBytes("<html>Source blocked</html>"), "Source access blocked."));
            var html = BoxScoreParserVerification.Fixture(omitQuarter: Mode == SourceMode.MissingQuarter);
            if (Mode == SourceMode.NegativeTotal) html = html.Replace("data-stat='pts'>124", "data-stat='pts'>-1");
            if (Mode == SourceMode.Anomalous) html = html.Replace("data-stat='ast_pct'>11.1", "data-stat='ast_pct'>-505.3");
            if (url.AbsolutePath.Contains("202510220OKC"))
            {
                html = html.Replace("202510210OKC", "202510220OKC").Replace("October 21, 2025", "October 22, 2025");
                if (Mode == SourceMode.Mixed) html = html.Replace("data-stat='T'>124", "data-stat='T'>123");
            }
            else if (Mode == SourceMode.Malformed) html = html.Replace("data-stat='T'>124", "data-stat='T'>123");
            else if (Mode == SourceMode.CupFinal) html = html.Replace("Houston Rockets at", "2025 NBA Cup Final: Houston Rockets at");
            else if (Mode == SourceMode.Playoffs) html = html.Replace("Houston Rockets at", "2026 NBA Finals Game 1: Houston Rockets at");
            return Task.FromResult(new FetchedDocument(url, 200, Encoding.UTF8.GetBytes(html), null));
        }
        private async Task<FetchedDocument> HoldAsync(CancellationToken cancellationToken)
        {
            HoldStarted.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan,cancellationToken);
            throw new InvalidOperationException("The cancelled source wait unexpectedly resumed.");
        }
        public static string Schedule(bool secondFinal)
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

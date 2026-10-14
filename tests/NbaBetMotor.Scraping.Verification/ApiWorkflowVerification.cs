using System.Net;
using System.Net.Http.Json;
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
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using Npgsql;

/// <summary>Uses only the explicitly isolated database and a fake workflow; no source HTTP requests.</summary>
internal static class ApiWorkflowVerification
{
    public static async Task RunAsync(string connectionString)
    {
        if (new NpgsqlConnectionStringBuilder(connectionString).Database?.StartsWith("nba_scrape_workflow_test_") != true)
            throw new InvalidOperationException("Only the isolated test database is allowed.");
        var workflow = new ControlledWorkflow();
        await using var app = BuildApp(connectionString, workflow);
        // Simulate a process that died after it wrote its running row.
        long staleId;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            staleId = (await scope.ServiceProvider.GetRequiredService<IScrapeRunService>()
                .StartAsync(new ScrapeRequest { SeasonEndYear = 2026 })).RunId;
            var repo = scope.ServiceProvider.GetRequiredService<IScrapeRunGameRepository>();
            await repo.RegisterAsync(new[] { "pending-game", "processing-game" }.Select(key => new ScrapeRunGame
            { RunId = staleId, GameKey = key, GameDate = new DateOnly(2025, 10, 21), AwayTeam = "Houston", HomeTeam = "Oklahoma City", AwayBrefCode = "HOU", HomeBrefCode = "OKC" }).ToArray());
            await repo.SetStateAsync(staleId, "processing-game", "processing");
        }
        await app.StartAsync();
        var jobs = app.Services.GetRequiredService<ScrapeJobCoordinator>();
        await WaitAsync(() => Task.FromResult(jobs.IsReady));
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!
            .Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(15) };
        using (var recovered = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{staleId}"))
            Check(recovered!.RootElement.GetProperty("run").GetProperty("status").GetString() == "failed",
                "A stale running job was not finalized on startup.");
        using (var recoveredGames = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{staleId}/games?group=unsaved"))
            Check(recoveredGames!.RootElement.GetProperty("items").EnumerateArray().All(row => row.GetProperty("status").GetString() == "interrupted"),
                "A restart lost pending/processing game history instead of marking it interrupted.");
        foreach (var request in new[]
        {
            new { seasonEndYear = 2026, mode = "daily", fromDate = (string?)null, toDate = (string?)null },
            new { seasonEndYear = 2026, mode = "unknown", fromDate = (string?)null, toDate = (string?)null },
            new { seasonEndYear = 1946, mode = "historical", fromDate = (string?)null, toDate = (string?)null },
            new { seasonEndYear = 2026, mode = "manual", fromDate = (string?)"2025-10-22", toDate = (string?)"2025-10-21" }
        })
        {
            using var invalid = await client.PostAsJsonAsync("/api/scraping/runs", request);
            Check(invalid.StatusCode == HttpStatusCode.BadRequest, "An invalid start request was not rejected synchronously.");
        }
        var control = workflow.Configure(ControlMode.Hold);
        using var caller = new CancellationTokenSource();
        var firstId = await StartAsync(client, caller.Token);
        caller.Cancel(); // The job must continue after its accepted request token disappears.
        await control.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<ISourceSnapshotRepository>().AddAsync(new SourceSnapshot
            {
                RunId = firstId,
                Url = "https://www.basketball-reference.com/fixture.html",
                HttpStatus = 200,
                BodySha256 = new string('a', 64),
                RawHtmlPath = "/private/secret/fixture.html",
                ParserVersion = "bref-html-v1"
            });
        using (var detail = await client.GetAsync($"/api/scraping/runs/{firstId}"))
        {
            var body = await detail.Content.ReadAsStringAsync();
            Check(detail.IsSuccessStatusCode && !body.Contains("rawHtmlPath") && !body.Contains("/private/secret"),
                "Source metadata leaked an internal filesystem path.");
            using var json = JsonDocument.Parse(body);
            var run = json.RootElement.GetProperty("run");
            Check(run.GetProperty("status").GetString() == "running"
                && run.GetProperty("canCancel").GetBoolean()
                && run.GetProperty("progress").GetProperty("importedGames").GetInt32() == 2
                && run.GetProperty("parserVersion").GetString() == "bref-html-v1",
                "Accepted job progress or controlled parser version is incorrect.");
        }
        using (var competing = await client.PostAsJsonAsync("/api/scraping/runs", new { seasonEndYear = 2026 }))
            Check(competing.StatusCode == HttpStatusCode.Conflict, "Concurrent start did not return 409.");
        using (var cancelled = await client.PostAsync($"/api/scraping/runs/{firstId}/cancel", null))
            Check(cancelled.StatusCode == HttpStatusCode.Accepted, "Active cancellation was not accepted.");
        await WaitForTerminalAsync(client, firstId, "partial", 2, 1);
        using (var cancelledAgain = await client.PostAsync($"/api/scraping/runs/{firstId}/cancel", null))
            Check(cancelledAgain.StatusCode == HttpStatusCode.Conflict, "A completed job accepted cancellation.");
        using (var missing = await client.GetAsync("/api/scraping/runs/9223372036854775807"))
            Check(missing.StatusCode == HttpStatusCode.NotFound, "An unknown run did not return 404.");
        using (var invalidLimit = await client.GetAsync("/api/scraping/runs?limit=201"))
            Check(invalidLimit.StatusCode == HttpStatusCode.BadRequest, "Unbounded run list limit was accepted.");
        workflow.Configure(ControlMode.Fatal);
        var fatalId = await StartAsync(client);
        await WaitForTerminalAsync(client, fatalId, "partial", 2, 1);
        workflow.Configure(ControlMode.Success);
        var successId = await StartAsync(client);
        await WaitForTerminalAsync(client, successId, "succeeded", 1, 0);
        control = workflow.Configure(ControlMode.FinalizationRetry);
        var retryId = await StartAsync(client);
        await control.FinalizationFailed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await WaitAsync(async () =>
        {
            using var json = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{retryId}");
            return json!.RootElement.GetProperty("run").GetProperty("executionState").GetString() == "finalization_pending";
        });
        using (var competing = await client.PostAsJsonAsync("/api/scraping/runs", new { seasonEndYear = 2026 }))
            Check(competing.StatusCode == HttpStatusCode.Conflict, "The worker accepted work before its terminal state was persisted.");
        using (var cancelFinalization = await client.PostAsync($"/api/scraping/runs/{retryId}/cancel", null))
            Check(cancelFinalization.StatusCode == HttpStatusCode.Conflict, "Cancellation interrupted terminal state persistence.");
        await WaitForTerminalAsync(client, retryId, "succeeded", 1, 0);
        control = workflow.Configure(ControlMode.Hold);
        var shutdownId = await StartAsync(client);
        await control.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await app.StopAsync();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var stopped = await scope.ServiceProvider.GetRequiredService<IScrapeRunRepository>().GetByIdAsync(shutdownId);
            Check(stopped?.Status == "partial" && stopped.FinishedAt is not null,
                "Graceful shutdown left an active run without a persisted terminal state.");
        }
        Console.WriteLine("Real HTTP API start/status/progress/409/cancel/validation/restart/shutdown checks passed with an isolated database and fake workflow.");
    }

    private static WebApplication BuildApp(string connectionString, ControlledWorkflow workflow)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ApplicationName = typeof(ScrapingController).Assembly.GetName().Name,
            ContentRootPath = Path.GetTempPath(),
            EnvironmentName = "Testing"
        });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:NbaBetMotor"] = connectionString });
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddApplication();
        builder.Services.AddSingleton<IScrapeWorkflow>(workflow);
        builder.Services.AddScoped<ScrapeRunService>();
        builder.Services.AddScoped<IScrapeRunService>(sp => new FinalizationProbe(
            sp.GetRequiredService<ScrapeRunService>(), workflow));
        builder.Services.AddSingleton<ScrapeJobCoordinator>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<ScrapeJobCoordinator>());
        builder.Services.AddControllers().AddApplicationPart(typeof(ScrapingController).Assembly);
        var app = builder.Build();
        app.UseMiddleware<ApiExceptionMiddleware>();
        app.MapControllers();
        return app;
    }

    private static async Task<long> StartAsync(HttpClient client, CancellationToken cancellationToken = default)
    {
        using var response = await client.PostAsJsonAsync("/api/scraping/runs",
            new { seasonEndYear = 2026, mode = "manual", parserVersion = "client-must-not-control-this" }, cancellationToken);
        Check(response.StatusCode == HttpStatusCode.Accepted && response.Headers.Location is not null,
            "Start did not return 202 and a status Location.");
        using var json = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken);
        return json!.RootElement.GetProperty("runId").GetInt64();
    }

    private static async Task WaitForTerminalAsync(HttpClient client, long runId, string expectedStatus,
        int imported, int failed)
    {
        await WaitAsync(async () =>
        {
            using var json = await client.GetFromJsonAsync<JsonDocument>($"/api/scraping/runs/{runId}");
            var run = json!.RootElement.GetProperty("run");
            if (run.GetProperty("status").GetString() == "running" || run.GetProperty("executionState").GetString() != "finished")
                return false;
            Check(run.GetProperty("status").GetString() == expectedStatus
                && run.GetProperty("progress").GetProperty("importedGames").GetInt32() == imported
                && run.GetProperty("progress").GetProperty("failedGames").GetInt32() == failed,
                "Terminal run lost its progress counters or has an incorrect status.");
            return true;
        });
    }

    private static async Task WaitAsync(Func<Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!await condition()) await Task.Delay(25, timeout.Token);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private enum ControlMode { Hold, Fatal, Success, FinalizationRetry }
    private sealed class Control(ControlMode mode)
    {
        public ControlMode Mode { get; } = mode;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FinalizationFailed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int CompletionFailures = mode == ControlMode.FinalizationRetry ? 1 : 0;
    }
    private sealed class FinalizationProbe(ScrapeRunService inner, ControlledWorkflow workflow) : IScrapeRunService
    {
        public Task<ScrapeRunContext> StartAsync(ScrapeRequest request, CancellationToken cancellationToken = default)
            => inner.StartAsync(request, cancellationToken);
        public Task<ScrapeRun> CompleteAsync(ScrapeRunContext context, ScrapeRunOutcome outcome,
            CancellationToken cancellationToken = default)
        {
            if (workflow.FailCompletion()) throw new TimeoutException("Sensitive storage failure.");
            return inner.CompleteAsync(context, outcome, cancellationToken);
        }
        public Task<ScrapeRunCompletion> ExecuteAsync(ScrapeRequest request,
            Func<ScrapeRunContext, CancellationToken, Task<ScrapeRunOutcome>> operation,
            CancellationToken cancellationToken = default) => inner.ExecuteAsync(request, operation, cancellationToken);
    }
    private sealed class ControlledWorkflow : IScrapeWorkflow
    {
        private Control _control = new(ControlMode.Success);
        public Control Configure(ControlMode mode) => _control = new Control(mode);
        public bool FailCompletion()
        {
            var control = _control;
            if (Interlocked.Decrement(ref control.CompletionFailures) < 0) return false;
            control.FinalizationFailed.TrySetResult();
            return true;
        }
        public async Task<ScrapeRunOutcome> ExecuteAsync(ScrapeRunContext context,
            Action<ScrapeProgress>? reportProgress = null, CancellationToken cancellationToken = default)
        {
            var control = _control;
            reportProgress?.Invoke(new("importing_game", 3, control.Mode is ControlMode.Success or ControlMode.FinalizationRetry ? 1 : 2, 1, 0,
                "202510210OKC", "Fixture progress."));
            control.Started.TrySetResult();
            if (control.Mode == ControlMode.Hold) await Task.Delay(Timeout.Infinite, cancellationToken);
            if (control.Mode == ControlMode.Fatal) throw new InvalidOperationException("Sensitive detail must not be exposed.");
            return new(1, 1, 0);
        }
    }
}

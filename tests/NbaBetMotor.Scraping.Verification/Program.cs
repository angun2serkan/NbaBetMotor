// From server: dotnet run --project tests/NbaBetMotor.Scraping.Verification
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Playwright;
using NbaBetMotor.Infrastructure.Scraping;

if (args.SequenceEqual(new[] { "--h2-r08-analysis-only" }))
{
    R08AnalysisVerification.Run();
    return;
}

if (args.SequenceEqual(new[] { "--h2-r07-analysis-only" }))
{
    R07AnalysisVerification.Run();
    return;
}

if (args.SequenceEqual(new[] { "--h2-r06-analysis-only" }))
{
    R06AnalysisVerification.Run();
    return;
}

if (args.SequenceEqual(new[] { "--h2-r05-analysis-only" }))
{
    R05AnalysisVerification.Run();
    return;
}

if (args.SequenceEqual(new[] { "--h2-r04-analysis-only" }))
{
    R04AnalysisVerification.Run();
    return;
}

if (args.SequenceEqual(new[] { "--depth-reviews-only" }))
{
    await DepthChartReviewVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--install-halftime-chromium" }))
{
    Environment.ExitCode = Microsoft.Playwright.Program.Main(new[] { "install", "chromium" });
    return;
}

if (args.SequenceEqual(new[] { "--verify-halftime-chromium" }))
{
    using var playwright = await Playwright.CreateAsync();
    await using var browser = await playwright.Chromium.LaunchAsync(new() { Headless = true });
    var page = await browser.NewPageAsync();
    await page.SetContentAsync("<h1>Halftime Chromium check</h1>");
    var heading = await page.GetByRole(AriaRole.Heading).InnerTextAsync();
    if (heading != "Halftime Chromium check")
        throw new InvalidOperationException($"Unexpected page heading: {heading}");

    Console.WriteLine($"Halftime Chromium verification passed (Chromium {browser.Version}).");
    return;
}

if (args.SequenceEqual(new[] { "--halftime-odds-only" }))
{
    await HalftimeOddsApiVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--historical-cleanup-only" }))
{
    await HistoricalCleanupJobVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--historical-cleanup-regressions-only" }))
{
    await HistoricalCleanupJobVerification.RunRegressionsAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--inactive-roster-only" }))
{
    PlayerCardsVerification.Run();
    HistoricalTimelineVerification.Run();
    return;
}

if (args.SequenceEqual(new[] { "--historical-monthly-scale-setup" }))
{
    await HistoricalMonthlyScaleVerification.SetupAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--inactive-roster-persistence-only" }))
{
    await SameDateRosterPersistenceVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.Length == 3 && args[0] == "--historical-monthly-scale-worker" && int.TryParse(args[2], out var scaleDays))
{
    await HistoricalMonthlyScaleVerification.RunWorkerAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."), args[1], scaleDays);
    return;
}

if (args.SequenceEqual(new[] { "--historical-weekly-pilot-only" }))
{
    await HistoricalWeeklyPilotVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--historical-player-days-only" }))
{
    await HistoricalPlayerDayVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--historical-queue-only" }))
{
    await HistoricalDatasetQueueVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--historical-runtime-only" }))
{
    var connection = Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required.");
    await HistoricalDatasetRuntimeVerification.RunAsync(connection);
    await HistoricalWorkerVerification.RunAsync(connection);
    return;
}

if (args.SequenceEqual(new[] { "--historical-publication-only" }))
{
    await HistoricalDatasetPublicationVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--historical-model-read-only" }))
{
    await HistoricalModelReadVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--depth-reads-only" }))
{
    var connection = Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required.");
    await DepthChartListingVerification.RunAsync(connection);
    await TeamsVerification.RunAsync(connection);
    return;
}

if (args.SequenceEqual(new[] { "--h2-studies-only" }) || args.SequenceEqual(new[] { "--h2-studies-http-only" }))
{
    await H2MinutesStudiesVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."), args[0] == "--h2-studies-http-only");
    return;
}

if (args.SequenceEqual(new[] { "--historical-read-api-only" }))
{
    await HistoricalReadApiVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--historical-production-api-only" }))
{
    await HistoricalProductionApiVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required."));
    return;
}

if (args.SequenceEqual(new[] { "--player-card-archive-only" }))
{
    var connection = Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")
        ?? throw new InvalidOperationException("An isolated PostgreSQL test connection is required.");
    await AnnualCardManagementVerification.RunAsync(connection);
    await DailyCardManagementVerification.RunAsync(connection);
    return;
}

ScheduleParserVerification.Run();
H2MinutesStudiesVerification.RunProtocol();
PlayerCardsVerification.Run();
HistoricalTimelineVerification.Run();
await SeasonCardGenerationVerification.RunAsync();
await DailyStateGenerationVerification.RunAsync();
DepthChartParserVerification.Run();
BoxScoreParserVerification.Run();
NbaPageParserVerification.Run();
EspnDepthChartParserVerification.Run();
TeamTurnoverReviewVerification.Run();
await TransportVerification.RunAsync();
await NbaTransportVerification.RunAsync();
await EspnTransportVerification.RunAsync();
await NbaScrapeWorkflowVerification.RunAsync();
if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")))
{
    await EfCoreVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await PlayerCardPersistenceVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalDatasetStorageVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalDatasetSourceVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await SameDateRosterPersistenceVerification.RunInSeparateProcessAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalCleanupJobVerification.RunInSeparateProcessAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalPlayerDayVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalDatasetQueueVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalDatasetRuntimeVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalWorkerVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalDatasetPublicationVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalModelReadVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalReadApiVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HistoricalProductionApiVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await DailyCardManagementVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await DailyCardWorkerVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await AnnualCardManagementVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await NbaProviderBoundaryVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await NbaSourceImportVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await EspnIdentityVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await EspnDepthChartWorkflowVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await NbaApiWorkflowVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await HalftimeOddsApiVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await DepthChartPersistenceVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await DepthChartLayoutPersistenceVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await DepthChartLayoutVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await DepthChartReviewVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await DepthChartWorkflowVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await DepthChartListingVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await BoxScoreListingVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await TeamsVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await PlayersVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await BusinessWorkflowVerification.RunAsync();
    await EndToEndScrapingVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await ApiWorkflowVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    await DataReviewVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!);
    if (Environment.GetEnvironmentVariable("NBA_SAVED_MIL_HTML") is { Length: > 0 } milHtml)
        await SavedDataReviewVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!, milHtml);
    if (Environment.GetEnvironmentVariable("NBA_SAVED_UTA_HTML") is { Length: > 0 } savedHtml)
        await SavedBoxScoreWarningVerification.RunAsync(Environment.GetEnvironmentVariable("NBA_SCRAPE_TEST_CONNECTION_STRING")!, savedHtml);
}

static class TransportVerification
{
    private static readonly Uri Allowed = new("https://www.basketball-reference.com/leagues/NBA_2026_games.html");
    private static int _checks;

    public static async Task RunAsync()
    {
        var clock = new ManualClock();
        var options = new ScrapingOptions { DelayMilliseconds = 0, MaxAttempts = 999 };
        var limiter = new BasketballReferenceRequestLimiter(clock, options);
        Assert(limiter.MinimumDelay == TimeSpan.FromMilliseconds(3100), "Delay cannot exceed the rate ceiling");
        var handler = new Handler(clock, (_, count, _) => Task.FromResult(Response(count < 3 ? 500 : 200, count < 3 ? "temporary" : "ok")));
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var client = Client(http, limiter, clock);
        var success = await PumpAsync(client.FetchAsync(Allowed), clock);
        Assert(success.HttpStatus == 200 && Encoding.UTF8.GetString(success.Body) == "ok" && success.ErrorText is null, "Transient response retries to success");
        Assert(handler.Started.Count == 3, "Attempt cap clamps to three");
        Assert(handler.Started[0] >= limiter.MinimumDelay, "Initial request waits after limiter construction");
        AssertGaps(handler.Started, TimeSpan.FromMilliseconds(3100));

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, _, _) => Task.FromResult(Response(503, "still unavailable")));
        using var failingHttp = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var failed = await PumpAsync(Client(failingHttp, limiter, clock).FetchAsync(Allowed), clock);
        Assert(handler.Started.Count == 3 && failed.HttpStatus == 503 && Encoding.UTF8.GetString(failed.Body) == "still unavailable" && failed.ErrorText is not null, "Exhausted status preserves source evidence");
        AssertGaps(handler.Started, TimeSpan.FromMilliseconds(3100));

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, _, _) => Task.FromResult(Response(404, "not found body")));
        using var notFoundHttp = new HttpClient(handler);
        var notFound = await PumpAsync(Client(notFoundHttp, limiter, clock).FetchAsync(Allowed), clock);
        Assert(notFound.HttpStatus == 404 && handler.Started.Count == 1 && Encoding.UTF8.GetString(notFound.Body) == "not found body", "Nontransient failures retain bytes without retry");

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, count, _) => Task.FromResult(Response(count == 1 ? 403 : 200, "blocked evidence")));
        using var blockedHttp = new HttpClient(handler);
        client = Client(blockedHttp, limiter, clock);
        var forbidden = await PumpAsync(client.FetchAsync(Allowed), clock);
        var blocked = await PumpAsync(client.FetchAsync(Allowed), clock);
        Assert(forbidden.HttpStatus == 403 && forbidden.Body.Length > 0 && limiter.IsBlocked, "403 source body retained and global block set");
        Assert(handler.Started.Count == 1 && blocked.HttpStatus is null && blocked.ErrorText is not null, "403 suppresses subsequent jobs without an HTTP call");
        limiter.ResetBlock();
        var resumed = await PumpAsync(client.FetchAsync(Allowed), clock);
        Assert(resumed.HttpStatus == 200 && handler.Started.Count == 2, "Explicit reset resumes access");
        AssertGaps(handler.Started, TimeSpan.FromMilliseconds(3100));

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, count, _) =>
        {
            var response = Response(count == 1 ? 429 : 200, "cooldown");
            if (count == 1) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(10));
            return Task.FromResult(response);
        });
        using var cooldownHttp = new HttpClient(handler);
        client = Client(cooldownHttp, limiter, clock);
        var twoJobs = Task.WhenAll(client.FetchAsync(Allowed), client.FetchAsync(Allowed));
        await PumpAsync(twoJobs, clock);
        Assert(handler.Started.Count == 3, "Both jobs share retries and cooldown");
        Assert(handler.Started[1] - handler.Started[0] >= TimeSpan.FromSeconds(10), "Retry-After delays all waiting jobs");
        AssertGaps(handler.Started, TimeSpan.FromMilliseconds(3100));

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, count, _) =>
        {
            var response = Response(count == 1 ? 302 : 200, "redirect body");
            if (count == 1) response.Headers.Location = new Uri("/boxscores/202510210OKC.html", UriKind.Relative);
            return Task.FromResult(response);
        });
        using var redirectHttp = new HttpClient(handler);
        var redirected = await PumpAsync(Client(redirectHttp, limiter, clock).FetchAsync(Allowed), clock);
        Assert(redirected.HttpStatus == 200 && redirected.Url.AbsolutePath == "/boxscores/202510210OKC.html" && handler.Started.Count == 2, "Manual relative redirect keeps actual fetched URL");
        AssertGaps(handler.Started, TimeSpan.FromMilliseconds(3100));

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, _, _) =>
        {
            var response = Response(302, "foreign evidence");
            response.Headers.Location = new Uri("https://example.invalid/stolen");
            return Task.FromResult(response);
        });
        using var foreignHttp = new HttpClient(handler);
        client = Client(foreignHttp, limiter, clock);
        var foreign = await PumpAsync(client.FetchAsync(Allowed), clock);
        Assert(handler.Started.Count == 1 && foreign.Url == Allowed && foreign.HttpStatus == 302 && foreign.ErrorText is not null && foreign.Body.Length > 0, "Foreign redirect blocked with current response evidence retained");
        foreach (var invalid in new[] { "http://www.basketball-reference.com/", "https://www.basketball-reference.com:444/", "https://www.basketball-reference.com.evil.invalid/", "https://user@www.basketball-reference.com/" })
        {
            var rejected = false;
            try { await client.FetchAsync(new Uri(invalid)); } catch (ArgumentException) { rejected = true; }
            Assert(rejected && handler.Started.Count == 1, "Invalid origin rejected before HTTP");
        }

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, _, _) =>
        {
            var response = Response(302, "loop");
            response.Headers.Location = new Uri("/loop", UriKind.Relative);
            return Task.FromResult(response);
        });
        using var loopHttp = new HttpClient(handler);
        var loop = await PumpAsync(Client(loopHttp, limiter, clock).FetchAsync(Allowed), clock);
        Assert(handler.Started.Count == 6 && loop.HttpStatus == 302 && loop.ErrorText!.Contains("limit"), "Redirect chain stops after five followed redirects");
        AssertGaps(handler.Started, TimeSpan.FromMilliseconds(3100));

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, _, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException("Password=do-not-expose")));
        using var networkHttp = new HttpClient(handler);
        var network = await PumpAsync(Client(networkHttp, limiter, clock).FetchAsync(Allowed), clock);
        Assert(handler.Started.Count == 3 && network.HttpStatus is null && !network.ErrorText!.Contains("do-not-expose"), "Network failures retry without exposing exception text");

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new UnknownLengthContent(new byte[BasketballReferenceClient.MaxBodyBytes + 1])
        }));
        using var unknownHttp = new HttpClient(handler);
        var oversized = await PumpAsync(Client(unknownHttp, limiter, clock).FetchAsync(Allowed), clock);
        Assert(oversized.HttpStatus == 200 && oversized.Body.Length == BasketballReferenceClient.MaxBodyBytes && oversized.ErrorText!.Contains("10 MiB") && handler.Started.Count == 1, "Unknown content length bounded to 10 MiB");

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        var countCalls = 0;
        await PumpAsync(limiter.ExecuteAsync(_ => Task.FromResult(++countCalls)), clock);
        var originalCompletion = clock.Elapsed;
        using var cancelled = new CancellationTokenSource();
        var queued = limiter.ExecuteAsync(_ => Task.FromResult(++countCalls), cancelled.Token);
        cancelled.Cancel();
        var cancelledObserved = false;
        try { await queued; } catch (OperationCanceledException) { cancelledObserved = true; }
        var third = await PumpAsync(limiter.ExecuteAsync(_ => Task.FromResult(++countCalls)), clock);
        Assert(cancelledObserved && third == 2 && clock.Elapsed - originalCompletion < TimeSpan.FromSeconds(6.2), "Cancelled waiting work reserves no extra request gap");

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        var firstCompleted = TimeSpan.Zero;
        var nextStarted = TimeSpan.Zero;
        var longRequest = limiter.ExecuteAsync(async token =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), clock, token);
            firstCompleted = clock.Elapsed;
            return 1;
        });
        var nextRequest = limiter.ExecuteAsync(_ =>
        {
            nextStarted = clock.Elapsed;
            return Task.FromResult(2);
        });
        await PumpAsync(Task.WhenAll(longRequest, nextRequest), clock);
        Assert(firstCompleted >= TimeSpan.FromSeconds(5) && nextStarted - firstCompleted >= TimeSpan.FromMilliseconds(3100), "Gap measured from prior completion, including long-running requests");

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, _, token) =>
        {
            var response = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            token.Register(() => response.TrySetCanceled(token));
            return response.Task;
        });
        using var timeoutHttp = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        var timedOut = await PumpAsync(Client(timeoutHttp, limiter, clock).FetchAsync(Allowed), clock);
        Assert(handler.Started.Count == 3 && timedOut.HttpStatus is null && timedOut.ErrorText!.Contains("timed out") && clock.Elapsed >= TimeSpan.FromSeconds(90), "TimeProvider timeout bounded and retried three times");

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new ThrowingContent() }));
        using var bodyFailureHttp = new HttpClient(handler);
        var failedForbidden = await PumpAsync(Client(bodyFailureHttp, limiter, clock).FetchAsync(Allowed), clock);
        Assert(handler.Started.Count == 1 && failedForbidden.HttpStatus == 403 && failedForbidden.ErrorText is not null && limiter.IsBlocked, "Failed forbidden response body never retries or loses received status");

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions { DelayMilliseconds = 1 });
        var starts = new System.Collections.Generic.List<TimeSpan>();
        var requests = Enumerable.Range(0, 30).Select(index => limiter.ExecuteAsync(_ =>
        {
            starts.Add(clock.Elapsed);
            return Task.FromResult(index);
        })).ToArray();
        await PumpAsync(Task.WhenAll(requests), clock);
        Assert(starts.Count == 30, "Thirty actual requests observed for rolling-window verification");
        foreach (var start in starts)
        {
            var windowCount = starts.Count(candidate => candidate >= start && candidate < start + TimeSpan.FromSeconds(60));
            Assert(windowCount <= BasketballReferenceRequestLimiter.MaxRequestsPerMinute, "Every sliding 60-second request window stays at or below twenty");
        }

        clock = new ManualClock();
        limiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        await PumpAsync(limiter.ExecuteAsync(_ => Task.FromResult(1)), clock);
        var previousCompletion = clock.Elapsed;
        var restarted = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        var restartStart = TimeSpan.Zero;
        await PumpAsync(restarted.ExecuteAsync(_ =>
        {
            restartStart = clock.Elapsed;
            return Task.FromResult(2);
        }), clock);
        Assert(restartStart - previousCompletion >= restarted.MinimumDelay, "Sequential instance restart preserves minimum request spacing");

        var directory = Path.Combine(Path.GetTempPath(), "nba-raw-html-check-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileRawHtmlStore(new ScrapingOptions { RawHtmlDirectory = directory });
            var bytes = Encoding.UTF8.GetBytes("<html>Quoted player's source Şengün</html>");
            var saved = await Task.WhenAll(Enumerable.Range(0, 16).Select(_ => store.SaveAsync(bytes)));
            Assert(saved.All(file => file.Path == saved[0].Path && file.Sha256 == saved[0].Sha256), "Concurrent identical bodies share one content-addressed file");
            Assert(saved[0].Sha256.Length == 64 && saved[0].Sha256.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f'), "Hash stored as lowercase SHA256");
            Assert((await File.ReadAllBytesAsync(saved[0].Path)).SequenceEqual(bytes), "Atomic file contains original raw bytes");
            Assert(Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Length == 1, "No temporary files retained");
            var cancelledSave = false;
            try { await store.SaveAsync(bytes, cancelled.Token); } catch (OperationCanceledException) { cancelledSave = true; }
            Assert(cancelledSave, "File storage honors cancellation even on reuse");
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }

        Console.WriteLine($"Transport verification passed: {_checks} assertions, no live HTTP requests.");
    }

    private static BasketballReferenceClient Client(HttpClient http, BasketballReferenceRequestLimiter limiter, TimeProvider clock) =>
        new(http, limiter, clock, NullLogger<BasketballReferenceClient>.Instance);

    private static HttpResponseMessage Response(int status, string body) => new((HttpStatusCode)status) { Content = new StringContent(body) };

    private static async Task<T> PumpAsync<T>(Task<T> task, ManualClock clock)
    {
        for (var step = 0; step < 50_000 && !task.IsCompleted; step++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(1);
        }
        Assert(task.IsCompleted, "Virtual-time operation completed");
        return await task;
    }

    private static void AssertGaps(System.Collections.Generic.IReadOnlyList<TimeSpan> starts, TimeSpan minimum)
    {
        for (var index = 1; index < starts.Count; index++) Assert(starts[index] - starts[index - 1] >= minimum, "Every actual request observes the global minimum gap");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }

    private sealed class Handler : HttpMessageHandler
    {
        private readonly ManualClock _clock;
        private readonly Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> _respond;
        public System.Collections.Generic.List<TimeSpan> Started { get; } = [];
        public Handler(ManualClock clock, Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> respond) { _clock = clock; _respond = respond; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Started.Add(_clock.Elapsed);
            return _respond(request, Started.Count, cancellationToken);
        }
    }

    private sealed class UnknownLengthContent : HttpContent
    {
        private readonly byte[] _body;
        public UnknownLengthContent(byte[] body) { _body = body; }
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(_body).AsTask();
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new MemoryStream(_body, writable: false));
    }

    private sealed class ThrowingContent : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => Task.FromException(new IOException("read failed"));
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromException<Stream>(new IOException("read failed"));
    }
}

sealed class ManualClock : TimeProvider
{
    private readonly object _gate = new();
    private readonly System.Collections.Generic.List<ManualTimer> _timers = [];
    private long _ticks;
    public TimeSpan Elapsed => TimeSpan.FromTicks(GetTimestamp());
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Interlocked.Read(ref _ticks);
    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero) + Elapsed;
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        lock (_gate)
        {
            _timers.Add(timer);
            timer.Change(dueTime, period);
        }
        return timer;
    }
    public void Advance(TimeSpan time)
    {
        ManualTimer[] timers;
        long now;
        lock (_gate)
        {
            _ticks += time.Ticks;
            now = _ticks;
            timers = _timers.ToArray();
        }
        foreach (var timer in timers) timer.Fire(now);
    }
    private sealed class ManualTimer : ITimer
    {
        private readonly ManualClock _clock;
        private readonly TimerCallback _callback;
        private readonly object? _state;
        private long _due = long.MaxValue;
        private TimeSpan _period;
        public ManualTimer(ManualClock clock, TimerCallback callback, object? state) { _clock = clock; _callback = callback; _state = state; }
        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (_clock._gate)
            {
                _due = dueTime == Timeout.InfiniteTimeSpan ? long.MaxValue : _clock._ticks + dueTime.Ticks;
                _period = period;
            }
            return true;
        }
        public void Fire(long now)
        {
            lock (_clock._gate)
            {
                if (_due > now) return;
                _due = _period == Timeout.InfiniteTimeSpan ? long.MaxValue : now + _period.Ticks;
            }
            _callback(_state);
        }
        public void Dispose() { lock (_clock._gate) { _due = long.MaxValue; _clock._timers.Remove(this); } }
        public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
    }
}

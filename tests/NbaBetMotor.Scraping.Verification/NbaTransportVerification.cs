using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NbaBetMotor.Infrastructure.Scraping;
using NbaBetMotor.Infrastructure.Scraping.Nba;

static class NbaTransportVerification
{
    private static readonly Uri Allowed = new("https://www.nba.com/game/cle-vs-phi-0022600006/box-score");
    private static int _checks;

    public static async Task RunAsync()
    {
        var clock = new ManualClock();
        var limiter = new NbaRequestLimiter(clock, new NbaClientOptions { DelayMilliseconds = 0, MaxAttempts = 100 });
        var handler = new Handler(clock, (_, count, _) => Task.FromResult(Response(count < 3 ? 503 : 200, "source evidence")));
        using (var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan })
        {
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result.HttpStatus == 200 && result.ErrorText is null && handler.Starts.Count == 3 && Encoding.UTF8.GetString(result.Body) == "source evidence",
                "Transient NBA requests have a bounded three-attempt retry and retain successful bytes");
            Assert(handler.Starts[0] >= TimeSpan.FromMilliseconds(3100) && handler.Starts.Zip(handler.Starts.Skip(1), (a, b) => b - a)
                .All(value => value >= TimeSpan.FromMilliseconds(3100)), "Every NBA request, including retries, observes conservative spacing");
        }

        clock = new ManualClock();
        limiter = new NbaRequestLimiter(clock, new NbaClientOptions());
        var brefLimiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, count, _) => Task.FromResult(Response(count == 1 ? 403 : 200, "blocked body")));
        using (var http = new HttpClient(handler))
        {
            var client = Client(http, limiter, clock);
            var forbidden = await Pump(client.FetchAsync(Allowed), clock);
            var blocked = await Pump(client.FetchAsync(Allowed), clock);
            Assert(forbidden is { HttpStatus: 403, Body.Length: > 0 } && blocked.HttpStatus is null && handler.Starts.Count == 1 && limiter.IsBlocked,
                "A 403 body is retained and stops subsequent NBA requests without a retry");
            Assert(!brefLimiter.IsBlocked, "NBA blocked state does not pause Basketball Reference");
            limiter.ResetBlock();
            Assert((await Pump(client.FetchAsync(Allowed), clock)).HttpStatus == 200 && handler.Starts.Count == 2, "Explicit NBA reset resumes access");
        }

        clock = new ManualClock();
        limiter = new NbaRequestLimiter(clock, new NbaClientOptions());
        handler = new Handler(clock, (_, count, _) =>
        {
            var response = Response(count == 1 ? 429 : 200, "cooldown");
            if (count == 1) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(10));
            return Task.FromResult(response);
        });
        using (var http = new HttpClient(handler))
        {
            Assert((await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock)).HttpStatus == 200 && handler.Starts.Count == 2
                && handler.Starts[1] - handler.Starts[0] >= TimeSpan.FromSeconds(10), "NBA Retry-After is respected before a retry");
        }

        clock = new ManualClock();
        limiter = new NbaRequestLimiter(clock, new NbaClientOptions());
        handler = new Handler(clock, (_, count, _) =>
        {
            var response = Response(count == 1 ? 302 : 200, "redirected source");
            if (count == 1) response.Headers.Location = new Uri("/game/cle-vs-phi-0022600006", UriKind.Relative);
            return Task.FromResult(response);
        });
        using (var http = new HttpClient(handler))
        {
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result is { HttpStatus: 200, ErrorText: null } && result.Url.AbsolutePath == "/game/cle-vs-phi-0022600006" && handler.Starts.Count == 2,
                "A same-game redirect between observed base and box-score pages preserves actual source URL");
        }
        foreach (var destination in new[] { "https://example.com/source", "https://www.nba.com/game/cle-vs-phi-0022600007", "https://cdn.nba.com/static/json/liveData/boxscore/boxscore_0022600006.json" })
        {
            clock = new ManualClock();
            limiter = new NbaRequestLimiter(clock, new NbaClientOptions());
            handler = new Handler(clock, (_, _, _) =>
            {
                var response = Response(302, "rejected redirect evidence");
                response.Headers.Location = new Uri(destination);
                return Task.FromResult(response);
            });
            using var http = new HttpClient(handler);
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result.HttpStatus == 302 && result.ErrorText!.Contains("not allowed", StringComparison.Ordinal) && handler.Starts.Count == 1,
                "Redirects to another host, source game or unverified CDN product are rejected before another HTTP request");
        }

        clock = new ManualClock();
        limiter = new NbaRequestLimiter(clock, new NbaClientOptions());
        handler = new Handler(clock, (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new UnknownLengthContent(new byte[NbaClient.MaxBodyBytes + 1])
        }));
        using (var http = new HttpClient(handler))
        {
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result.HttpStatus == 200 && result.ErrorText!.Contains("10 MiB", StringComparison.Ordinal) && result.Body.Length == NbaClient.MaxBodyBytes
                && handler.Starts.Count == 1, "Unknown-length NBA responses are bounded and partial bytes cannot masquerade as success");
        }

        clock = new ManualClock();
        limiter = new NbaRequestLimiter(clock, new NbaClientOptions { RequestTimeoutSeconds = 2 });
        handler = new Handler(clock, async (_, _, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Response(200, "unreachable");
        });
        using (var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan })
        {
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result.HttpStatus is null && result.ErrorText!.Contains("timed out", StringComparison.Ordinal) && handler.Starts.Count == 3,
                "NBA timeout failures terminate after the bounded attempt count");
        }

        clock = new ManualClock();
        limiter = new NbaRequestLimiter(clock, new NbaClientOptions());
        handler = new Handler(clock, (_, _, _) => Task.FromResult(Response(200, "unused")));
        using (var http = new HttpClient(handler))
        {
            var client = Client(http, limiter, clock);
            foreach (var invalid in new[] { "http://www.nba.com/game/cle-vs-phi-0022600006", "https://www.nba.com:444/game/cle-vs-phi-0022600006", "https://user@www.nba.com/game/cle-vs-phi-0022600006", "https://www.nba.com/game/cle-vs-phi-0022600006?other=1", "https://www.nba.com/game/cle-vs-phi-0022600006#other", "https://www.nba.com/schedule" })
            {
                try { await client.FetchAsync(new Uri(invalid)); throw new InvalidOperationException("An invalid NBA source URL was accepted."); }
                catch (ArgumentException) { Assert(handler.Starts.Count == 0, "Unverified source URLs are rejected before any HTTP request"); }
            }
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            try { await client.FetchAsync(Allowed, cancel.Token); throw new InvalidOperationException("NBA cancellation was ignored."); }
            catch (OperationCanceledException) { Assert(handler.Starts.Count == 0, "Cancellation before a request consumes no HTTP call"); }
        }
        Console.WriteLine($"NBA transport verification passed: {_checks} assertions, fake HTTP only.");
    }

    private static NbaClient Client(HttpClient http, NbaRequestLimiter limiter, TimeProvider time) => new(http, limiter, time, NullLogger<NbaClient>.Instance);
    private static HttpResponseMessage Response(int status, string body) => new((HttpStatusCode)status) { Content = new StringContent(body) };
    private static async Task<T> Pump<T>(Task<T> task, ManualClock time)
    {
        for (var count = 0; count < 10000 && !task.IsCompleted; count++)
        { time.Advance(TimeSpan.FromMilliseconds(100)); await Task.Delay(1); }
        Assert(task.IsCompleted, "Fake-time NBA request completed");
        return await task;
    }
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }
    private sealed class Handler(ManualClock time, Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<TimeSpan> Starts { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        { Starts.Add(time.Elapsed); return respond(request, Starts.Count, cancellationToken); }
    }
    private sealed class UnknownLengthContent(byte[] body) : HttpContent
    {
        protected override bool TryComputeLength(out long length) { length = 0; return false; }
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(body).AsTask();
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new MemoryStream(body, writable: false));
    }
}

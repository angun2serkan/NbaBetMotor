using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using NbaBetMotor.Infrastructure.Scraping;
using NbaBetMotor.Infrastructure.Scraping.Espn;

static class EspnTransportVerification
{
    private static readonly Uri Allowed = new("https://www.espn.com/nba/team/depth/_/name/lal/los-angeles-lakers");
    private static int _checks;

    public static async Task RunAsync()
    {
        var clock = new ManualClock();
        var limiter = new EspnRequestLimiter(clock, new EspnClientOptions { DelayMilliseconds = 0, MaxAttempts = 100 });
        var handler = new Handler(clock, (_, count, _) => Task.FromResult(Response(count < 3 ? 503 : 200, "source evidence")));
        using (var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan })
        {
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result.HttpStatus == 200 && result.ErrorText is null && handler.Starts.Count == 3 && Encoding.UTF8.GetString(result.Body) == "source evidence",
                "Transient ESPN requests have a bounded three-attempt retry and retain successful bytes");
            Assert(handler.Starts[0] >= TimeSpan.FromMilliseconds(3100) && handler.Starts.Zip(handler.Starts.Skip(1), (a, b) => b - a)
                .All(value => value >= TimeSpan.FromMilliseconds(3100)), "Every ESPN request, including retries, observes conservative spacing");
        }

        clock = new ManualClock();
        limiter = new EspnRequestLimiter(clock, new EspnClientOptions());
        var brefLimiter = new BasketballReferenceRequestLimiter(clock, new ScrapingOptions());
        handler = new Handler(clock, (_, count, _) => Task.FromResult(Response(count == 1 ? 403 : 200, "blocked body")));
        using (var http = new HttpClient(handler))
        {
            var client = Client(http, limiter, clock);
            var forbidden = await Pump(client.FetchAsync(Allowed), clock);
            var blocked = await Pump(client.FetchAsync(Allowed), clock);
            Assert(forbidden is { HttpStatus: 403, Body.Length: > 0 } && blocked.HttpStatus is null && handler.Starts.Count == 1 && limiter.IsBlocked,
                "A 403 body is retained and stops subsequent ESPN requests without a retry");
            Assert(!brefLimiter.IsBlocked, "ESPN blocked state does not pause Basketball Reference");
            limiter.ResetBlock();
            Assert((await Pump(client.FetchAsync(Allowed), clock)).HttpStatus == 200 && handler.Starts.Count == 2, "Explicit ESPN reset resumes access");
        }

        clock = new ManualClock();
        limiter = new EspnRequestLimiter(clock, new EspnClientOptions());
        handler = new Handler(clock, (_, count, _) =>
        {
            var response = Response(count == 1 ? 429 : 200, "cooldown");
            if (count == 1) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(10));
            return Task.FromResult(response);
        });
        using (var http = new HttpClient(handler))
        {
            Assert((await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock)).HttpStatus == 200 && handler.Starts.Count == 2
                && handler.Starts[1] - handler.Starts[0] >= TimeSpan.FromSeconds(10), "ESPN Retry-After is respected before a retry");
        }

        clock = new ManualClock();
        limiter = new EspnRequestLimiter(clock, new EspnClientOptions());
        handler = new Handler(clock, (_, count, _) =>
        {
            var response = Response(count == 1 ? 302 : 200, "redirected source");
            if (count == 1) response.Headers.Location = new Uri("/nba/team/depth/_/name/lal", UriKind.Relative);
            return Task.FromResult(response);
        });
        using (var http = new HttpClient(handler))
        {
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result is { HttpStatus: 200, ErrorText: null } && result.Url.AbsolutePath == "/nba/team/depth/_/name/lal" && handler.Starts.Count == 2,
                "A same-team redirect between short and full depth-chart paths preserves actual source URL");
        }
        foreach (var destination in new[] { "https://example.com/source", "https://www.espn.com/nba/team/depth/_/name/bos", "https://www.espn.com/nba/team/roster/_/name/lal" })
        {
            clock = new ManualClock();
            limiter = new EspnRequestLimiter(clock, new EspnClientOptions());
            handler = new Handler(clock, (_, _, _) =>
            {
                var response = Response(302, "rejected redirect evidence");
                response.Headers.Location = new Uri(destination);
                return Task.FromResult(response);
            });
            using var http = new HttpClient(handler);
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result.HttpStatus == 302 && result.ErrorText!.Contains("not allowed", StringComparison.Ordinal) && handler.Starts.Count == 1,
                "Redirects to another host, source team or unverified product are rejected before another HTTP request");
        }

        clock = new ManualClock();
        limiter = new EspnRequestLimiter(clock, new EspnClientOptions());
        handler = new Handler(clock, (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new UnknownLengthContent(new byte[EspnClient.MaxBodyBytes + 1])
        }));
        using (var http = new HttpClient(handler))
        {
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result.HttpStatus == 200 && result.ErrorText!.Contains("10 MiB", StringComparison.Ordinal) && result.Body.Length == EspnClient.MaxBodyBytes
                && handler.Starts.Count == 1, "Unknown-length ESPN responses are bounded and partial bytes cannot masquerade as success");
        }

        clock = new ManualClock();
        limiter = new EspnRequestLimiter(clock, new EspnClientOptions { RequestTimeoutSeconds = 2 });
        handler = new Handler(clock, async (_, _, token) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            return Response(200, "unreachable");
        });
        using (var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan })
        {
            var result = await Pump(Client(http, limiter, clock).FetchAsync(Allowed), clock);
            Assert(result.HttpStatus is null && result.ErrorText!.Contains("timed out", StringComparison.Ordinal) && handler.Starts.Count == 3,
                "ESPN timeout failures terminate after the bounded attempt count");
        }

        clock = new ManualClock();
        limiter = new EspnRequestLimiter(clock, new EspnClientOptions());
        handler = new Handler(clock, (_, _, _) => Task.FromResult(Response(200, "unused")));
        using (var http = new HttpClient(handler))
        {
            var client = Client(http, limiter, clock);
            foreach (var invalid in new[] { "http://www.espn.com/nba/team/depth/_/name/lal", "https://www.espn.com:444/nba/team/depth/_/name/lal", "https://user@www.espn.com/nba/team/depth/_/name/lal", "https://www.espn.com/nba/team/depth/_/name/lal?other=1", "https://www.espn.com/nba/team/depth/_/name/lal#other", "https://www.espn.com/nba/schedule" })
            {
                try { await client.FetchAsync(new Uri(invalid)); throw new InvalidOperationException("An invalid ESPN source URL was accepted."); }
                catch (ArgumentException) { Assert(handler.Starts.Count == 0, "Unverified source URLs are rejected before any HTTP request"); }
            }
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            try { await client.FetchAsync(Allowed, cancel.Token); throw new InvalidOperationException("ESPN cancellation was ignored."); }
            catch (OperationCanceledException) { Assert(handler.Starts.Count == 0, "Cancellation before a request consumes no HTTP call"); }
        }
        Console.WriteLine($"ESPN transport verification passed: {_checks} assertions, fake HTTP only.");
    }

    private static EspnClient Client(HttpClient http, EspnRequestLimiter limiter, TimeProvider time) => new(http, limiter, time, NullLogger<EspnClient>.Instance);
    private static HttpResponseMessage Response(int status, string body) => new((HttpStatusCode)status) { Content = new StringContent(body) };
    private static async Task<T> Pump<T>(Task<T> task, ManualClock time)
    {
        for (var count = 0; count < 10000 && !task.IsCompleted; count++)
        { time.Advance(TimeSpan.FromMilliseconds(100)); await Task.Delay(1); }
        Assert(task.IsCompleted, "Fake-time ESPN request completed");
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

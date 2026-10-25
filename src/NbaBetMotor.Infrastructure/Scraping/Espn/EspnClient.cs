using System.Net;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Application.DepthCharts.Espn;
using NbaBetMotor.Application.Scraping;

namespace NbaBetMotor.Infrastructure.Scraping.Espn;

public sealed class EspnClient : IEspnClient
{
    public const int MaxBodyBytes = 10 * 1024 * 1024;
    private const int MaxRedirects = 5;
    private readonly HttpClient _httpClient;
    private readonly EspnRequestLimiter _limiter;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<EspnClient> _logger;

    public EspnClient(
        HttpClient httpClient,
        EspnRequestLimiter limiter,
        TimeProvider timeProvider,
        ILogger<EspnClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(limiter);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        _httpClient = httpClient;
        _limiter = limiter;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<FetchedDocument> FetchAsync(Uri url, CancellationToken cancellationToken = default)
    {
        ValidateUrl(url);
        var currentUrl = url;
        var attempts = 0;
        var redirects = 0;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AttemptResult result;
            try
            {
                result = await _limiter.ExecuteAsync(token => SendOnceAsync(currentUrl, token), cancellationToken);
            }
            catch (EspnAccessBlockedException)
            {
                return new FetchedDocument(currentUrl, null, [],
                    "ESPN access is paused after HTTP 403; explicit reset is required.");
            }

            attempts++;
            if (result.RedirectUrl is not null)
            {
                if (redirects >= MaxRedirects)
                {
                    return result.Document with { ErrorText = "ESPN redirect limit exceeded." };
                }

                currentUrl = result.RedirectUrl;
                redirects++;
                attempts = 0;
                continue;
            }

            if (!result.Retryable || attempts >= _limiter.MaxAttempts)
            {
                return result.Document;
            }

            _logger.LogInformation("Retrying ESPN request after a transient response. HttpStatus={HttpStatus}; Attempt={Attempt}.",
                result.Document.HttpStatus, attempts + 1);
        }
    }

    private async Task<AttemptResult> SendOnceAsync(Uri url, CancellationToken cancellationToken)
    {
        int? status = null;
        string? contentType = null;
        using var captured = new MemoryStream();
        using var timeout = new CancellationTokenSource(_limiter.RequestTimeout, _timeProvider);
        using var requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestCancellation.Token);
            status = (int)response.StatusCode;
            contentType = response.Content.Headers.ContentType?.ToString();

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                _limiter.Block();
                _logger.LogWarning("ESPN returned HTTP 403; access is paused across scraping jobs.");
            }

            ApplyRetryAfter(response);
            if (response.Content.Headers.ContentLength is > MaxBodyBytes ||
                !await CaptureBodyAsync(response.Content, captured, requestCancellation.Token))
            {
                return new AttemptResult(new FetchedDocument(url, status, captured.ToArray(),
                    "ESPN response body exceeds the 10 MiB limit.", contentType));
            }

            var document = new FetchedDocument(url, status, captured.ToArray(), response.IsSuccessStatusCode
                ? null
                : $"ESPN returned HTTP {status}.", contentType);

            if (IsRedirect(response.StatusCode))
            {
                var location = response.Headers.Location;
                if (location is null)
                {
                    return new AttemptResult(document with { ErrorText = "ESPN redirect has no destination." });
                }

                Uri destination;
                try
                {
                    destination = new Uri(url, location);
                    if (EspnSourceAddress.ValidateTeamDepthUrl(destination) != EspnSourceAddress.ValidateTeamDepthUrl(url))
                        throw new ArgumentException("ESPN redirects must retain the source team.");
                }
                catch (Exception exception) when (exception is ArgumentException or UriFormatException)
                {
                    return new AttemptResult(document with { ErrorText = "ESPN redirect destination is not allowed." });
                }

                return new AttemptResult(document, RedirectUrl: destination);
            }

            return new AttemptResult(document, Retryable: IsTransient(response.StatusCode));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new AttemptResult(new FetchedDocument(url, status, captured.ToArray(),
                "ESPN request timed out.", contentType), Retryable: status != (int)HttpStatusCode.Forbidden);
        }
        catch (HttpRequestException)
        {
            return new AttemptResult(new FetchedDocument(url, status, captured.ToArray(),
                "ESPN HTTP transport failed.", contentType), Retryable: status != (int)HttpStatusCode.Forbidden);
        }
        catch (IOException)
        {
            return new AttemptResult(new FetchedDocument(url, status, captured.ToArray(),
                "ESPN response could not be fully read.", contentType), Retryable: status != (int)HttpStatusCode.Forbidden);
        }
    }

    private void ApplyRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        if (retryAfter?.Date is DateTimeOffset retryAt)
        {
            _limiter.DeferUntil(retryAt);
        }
        else if (retryAfter?.Delta is TimeSpan delay && delay > TimeSpan.Zero)
        {
            var now = _timeProvider.GetUtcNow();
            var deadline = delay > DateTimeOffset.MaxValue - now
                ? DateTimeOffset.MaxValue
                : now + delay;
            _limiter.DeferUntil(deadline);
        }
    }

    private static async Task<bool> CaptureBodyAsync(HttpContent content, MemoryStream captured, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[8192];
        while (true)
        {
            var remaining = MaxBodyBytes - (int)captured.Length;
            var count = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining + 1)), cancellationToken);
            if (count == 0)
            {
                return true;
            }
            captured.Write(buffer, 0, Math.Min(count, remaining));
            if (count > remaining)
            {
                return false;
            }
        }
    }

    private static void ValidateUrl(Uri url) => EspnSourceAddress.ValidateTeamDepthUrl(url);

    private static bool IsRedirect(HttpStatusCode status) => (int)status is 301 or 302 or 303 or 307 or 308;

    private static bool IsTransient(HttpStatusCode status) => status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status is >= 500 and <= 599;

    private sealed record AttemptResult(FetchedDocument Document, bool Retryable = false, Uri? RedirectUrl = null);
}

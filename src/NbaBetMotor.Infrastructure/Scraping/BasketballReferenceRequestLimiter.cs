namespace NbaBetMotor.Infrastructure.Scraping;

/// <summary>Shares a hard ceiling of 20 requests per minute across all jobs, redirects and retries.</summary>
/// <remarks>
/// Run one active backend instance: this limiter coordinates requests within one process only.
/// A 3,100 millisecond completion-to-start gap provides margin around the 20-per-minute boundary.
/// The first request also waits after construction to preserve spacing across sequential backend restarts.
/// See <see href="https://www.sports-reference.com/bot-traffic.html">Sports Reference bot-traffic limits</see>.
/// </remarks>
public sealed class BasketballReferenceRequestLimiter
{
    public const int MaxRequestsPerMinute = 20;
    private const int MinimumSafeDelayMilliseconds = 3100;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _requests = new(1, 1);
    private readonly object _stateLock = new();
    private bool _hasCompletedRequest;
    private long _lastCompletion;
    private DateTimeOffset _cooldownUntil = DateTimeOffset.MinValue;
    private bool _blocked;

    public BasketballReferenceRequestLimiter(TimeProvider timeProvider, ScrapingOptions options)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(options.RequestTimeoutSeconds);

        _timeProvider = timeProvider;
        _hasCompletedRequest = true;
        _lastCompletion = timeProvider.GetTimestamp();
        MinimumDelay = TimeSpan.FromMilliseconds(Math.Max(MinimumSafeDelayMilliseconds, options.DelayMilliseconds));
        RequestTimeout = TimeSpan.FromSeconds(options.RequestTimeoutSeconds);
        MaxAttempts = Math.Clamp(options.MaxAttempts, 1, 3);
    }

    public TimeSpan MinimumDelay { get; }

    internal TimeSpan RequestTimeout { get; }

    internal int MaxAttempts { get; }

    public bool IsBlocked
    {
        get { lock (_stateLock) { return _blocked; } }
    }

    /// <summary>Queues work without reserving a request; cancellation before invocation consumes none.</summary>
    public async Task<T> ExecuteAsync<T>(Func<CancellationToken, Task<T>> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        await _requests.WaitAsync(cancellationToken);
        var started = false;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                TimeSpan delay;
                lock (_stateLock)
                {
                    if (_blocked)
                    {
                        throw new BasketballReferenceAccessBlockedException();
                    }

                    var requestGap = _hasCompletedRequest
                        ? MinimumDelay - _timeProvider.GetElapsedTime(_lastCompletion, _timeProvider.GetTimestamp())
                        : TimeSpan.Zero;
                    var cooldown = _cooldownUntil - _timeProvider.GetUtcNow();
                    delay = requestGap > cooldown ? requestGap : cooldown;
                }

                if (delay <= TimeSpan.Zero)
                {
                    break;
                }

                await Task.Delay(delay, _timeProvider, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            started = true;
            return await request(cancellationToken);
        }
        finally
        {
            if (started)
            {
                lock (_stateLock)
                {
                    _lastCompletion = _timeProvider.GetTimestamp();
                    _hasCompletedRequest = true;
                }
            }
            _requests.Release();
        }
    }

    /// <summary>Extends a shared Retry-After deadline across all waiting jobs.</summary>
    public void DeferUntil(DateTimeOffset retryAt)
    {
        lock (_stateLock)
        {
            if (retryAt > _cooldownUntil)
            {
                _cooldownUntil = retryAt.ToUniversalTime();
            }
        }
    }

    /// <summary>A 403 stops subsequent HTTP requests across all jobs.</summary>
    public void Block()
    {
        lock (_stateLock) { _blocked = true; }
    }

    /// <summary>Explicitly resumes blocked access while retaining spacing and Retry-After deadlines.</summary>
    public void ResetBlock()
    {
        lock (_stateLock) { _blocked = false; }
    }
}

public sealed class BasketballReferenceAccessBlockedException : InvalidOperationException
{
    public BasketballReferenceAccessBlockedException()
        : base("Basketball Reference access is paused after an HTTP 403 response; explicit reset is required.")
    {
    }
}

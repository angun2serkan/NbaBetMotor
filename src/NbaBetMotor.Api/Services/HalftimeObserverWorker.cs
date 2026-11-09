using System.Text.Json;
using NbaBetMotor.Application.Halftime;

namespace NbaBetMotor.Api.Services;

public sealed class HalftimeObserverWorker(
    IServiceScopeFactory scopes,
    INbaHalftimeLiveSource source,
    TimeProvider clock,
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<HalftimeObserverWorker> logger) : BackgroundService
{
    private readonly TimeSpan startDelay = TimeSpan.FromMinutes(Math.Clamp(configuration.GetValue("Halftime:StartDelayMinutes", 25), 0, 90));
    private readonly TimeSpan trackingWindow = TimeSpan.FromHours(Math.Clamp(configuration.GetValue("Halftime:TrackingHours", 6), 2, 18));
    private readonly TimeSpan normalInterval = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Halftime:NormalIntervalSeconds", 45), 15, 180));
    private readonly TimeSpan fastInterval = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Halftime:FastIntervalSeconds", 12), 5, 30));
    private readonly TimeSpan sourceTimeout = TimeSpan.FromSeconds(Math.Clamp(configuration.GetValue("Halftime:SourceTimeoutSeconds", 35), 10, 90));
    private readonly int concurrency = Math.Clamp(configuration.GetValue("Halftime:Concurrency", 3), 1, 6);
    private readonly IReadOnlySet<string> pilotGameIds = BilyonerBrowserPilot.GetGameIds(configuration["BilyonerPilot:GameIds"]);
    private readonly bool managedBilyoner = configuration.GetValue<bool>("Bilyoner:Managed");
    private readonly string diagnosticFile = Path.GetFullPath(configuration["Halftime:DiagnosticFile"]
        ?? Path.Combine("data", "logs", "halftime-worker.jsonl"), environment.ContentRootPath);
    private readonly SemaphoreSlim fileLock = new(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        await WriteFallbackAsync(null, "startup", "İlk yarı worker’ı çalışıyor.", stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), clock);
        try
        {
            do
            {
                try
                {
                    IReadOnlyList<HalftimeTrackingCandidate> due;
                    await using (var scope = scopes.CreateAsyncScope())
                        due = await scope.ServiceProvider.GetRequiredService<IHalftimeTrackingStore>()
                            .GetDueAsync(clock.GetUtcNow(), startDelay, trackingWindow, 24, stoppingToken);

                    await Parallel.ForEachAsync(due, new ParallelOptions
                    {
                        CancellationToken = stoppingToken,
                        MaxDegreeOfParallelism = concurrency
                    }, CheckAsync);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Halftime worker could not read the tracking queue.");
                    await WriteFallbackAsync(null, "fixture-read",
                        $"İzlenecek maçlar okunamadı ({exception.GetType().Name}).", stoppingToken);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async ValueTask CheckAsync(HalftimeTrackingCandidate candidate, CancellationToken ct)
    {
        HalftimeTrackingAttempt attempt;
        if (clock.GetUtcNow() >= candidate.ScheduledStartAtUtc + trackingWindow)
            attempt = Finish(candidate, "expired", "Takip süresi doldu. NBA’den devre verisi doğrulanamadı.");
        else
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(sourceTimeout);
            try
            {
                var game = await source.ReadAsync(candidate.NbaGameId, timeout.Token);
                attempt = Observe(candidate, game);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (OperationCanceledException)
            {
                attempt = Retry(candidate, "access", $"NBA kaynağı {sourceTimeout.TotalSeconds:0} saniye içinde yanıt vermedi.");
            }
            catch (NbaLiveSourceException exception)
            {
                attempt = Retry(candidate, exception.Stage, exception.Message);
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "NBA live check failed for {NbaGameId}.", candidate.NbaGameId);
                attempt = Retry(candidate, "access", $"NBA okuması beklenmedik bir hatayla kesildi ({exception.GetType().Name}).");
            }
        }

        for (var write = 1; write <= 3; write++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IHalftimeTrackingStore>().RecordAsync(candidate, attempt, ct);
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception exception)
            {
                logger.LogError(exception, "Halftime worker could not record {NbaGameId} at {Stage} (attempt {Attempt}).",
                    candidate.NbaGameId, attempt.Stage, write);
                await WriteFallbackAsync(candidate.NbaGameId, "persist",
                    $"Veritabanına yazılamadı ({write}/3, {exception.GetType().Name}). Sonuç: {attempt.Stage}. {attempt.Message}", ct);
                if (write < 3)
                    await Task.Delay(TimeSpan.FromSeconds(2 * write), clock, ct);
            }
        }
    }

    private HalftimeTrackingAttempt Observe(HalftimeTrackingCandidate candidate, NbaLiveGame game)
    {
        if (game.NbaGameId != candidate.NbaGameId
            || !MatchesTeam(game.HomeTeam, candidate.HomeTeam) || !MatchesTeam(game.AwayTeam, candidate.AwayTeam))
            return Retry(candidate, "identity", $"NBA maç bilgileri kayıtla eşleşmedi. NBA: {game.AwayTeam} – {game.HomeTeam} ({game.NbaGameId}).");

        var now = clock.GetUtcNow();
        switch (game.State)
        {
            case NbaLiveState.SecondHalfOrFinal:
                return Finish(candidate, "missed", "Üçüncü çeyrek başladı. Geçerli devre verisi yakalanamadı.", secondHalfObserved: true);
            case NbaLiveState.PostponedOrCancelled:
                return Finish(candidate, "postponed", "NBA maçı ertelenmiş veya iptal edilmiş olarak gösteriyor.");
            case NbaLiveState.Halftime:
                var confirmedAt = candidate.ConfirmedAtUtc ?? now;
                if (candidate.Status == "captured")
                    return new("captured", "status", "info", "NBA devre durumunu yeniden teyit etti.",
                        now, now + fastInterval, confirmedAt, LastConfirmedHalftimeAtUtc: now);

                var pending = candidate.PendingCapture;
                if (game.HomeScore is not null && game.AwayScore is not null)
                {
                    var capture = new HalftimeCapture(confirmedAt, now, game.HomeScore, game.AwayScore, game.Statistics, game.SourceUrl);
                    if (game.HasCompleteStatistics && game.Statistics is not null)
                        return new("captured", "box-score", "info", "İlk yarı skoru, takım ve oyuncu istatistikleri kaydedildi.",
                            now, managedBilyoner || pilotGameIds.Contains(candidate.NbaGameId) ? now + fastInterval : null, confirmedAt,
                            Capture: capture, LastConfirmedHalftimeAtUtc: now);
                    if (pending?.Statistics is null || game.Statistics is not null)
                        pending = capture;
                }
                var issue = game.StatisticsIssue ?? "Devre teyit edildi. NBA box-score henüz eksik.";
                return new("watching", "box-score", "warning", issue + " Yeniden denenecek.",
                    now, now + fastInterval, confirmedAt, pending, LastConfirmedHalftimeAtUtc: now);
            default:
                if (candidate.ConfirmedAtUtc is not null)
                    return new(candidate.Status == "captured" ? "captured" : "watching", "status", "warning",
                        "NBA daha erken bir maç durumu döndürdü. Devre teyidi yenilenmedi.", now, now + fastInterval,
                        candidate.ConfirmedAtUtc, candidate.PendingCapture);

                var fast = game.State == NbaLiveState.SecondQuarter && game.SecondsRemaining is <= 120;
                var message = game.State switch
                {
                    NbaLiveState.Scheduled => "NBA maçın başlamasını bekliyor.",
                    NbaLiveState.FirstQuarter => "NBA birinci çeyreği gösteriyor.",
                    _ => "NBA ikinci çeyreği gösteriyor."
                };
                return new("watching", "status", "info", message, now, now + (fast ? fastInterval : normalInterval),
                    candidate.ConfirmedAtUtc, candidate.PendingCapture);
        }
    }

    private HalftimeTrackingAttempt Finish(HalftimeTrackingCandidate candidate, string status, string message, bool secondHalfObserved = false)
    {
        var now = clock.GetUtcNow();
        DateTimeOffset? firstSecondHalfAt = secondHalfObserved ? now : null;
        if (candidate.Status == "captured")
        {
            var phaseMessage = status switch
            {
                "missed" => "NBA ikinci yarıyı gösteriyor. Devre izlemesi tamamlandı.",
                "expired" => "Devre izleme süresi doldu. İkinci yarı teyidi alınamadı.",
                _ => message
            };
            return new("captured", "status", secondHalfObserved ? "info" : "warning", phaseMessage, now, null,
                candidate.ConfirmedAtUtc, FirstSecondHalfAtUtc: firstSecondHalfAt);
        }
        return candidate.PendingCapture is { } pending
            ? new("partial", "box-score", "warning", "Devrede doğrulanabilen veriler kaydedildi. NBA box-score eksik kaldı.",
                now, null, candidate.ConfirmedAtUtc, Capture: pending, FirstSecondHalfAtUtc: firstSecondHalfAt)
            : new(status, "status", "warning", message, now, null, candidate.ConfirmedAtUtc, FirstSecondHalfAtUtc: firstSecondHalfAt);
    }

    private HalftimeTrackingAttempt Retry(HalftimeTrackingCandidate candidate, string stage, string message)
    {
        var now = clock.GetUtcNow();
        var interval = candidate.ConfirmedAtUtc is null ? normalInterval : fastInterval;
        return new(candidate.Status == "captured" ? "captured" : "source-error", stage, "error", message, now, now + interval,
            candidate.ConfirmedAtUtc, candidate.PendingCapture);
    }

    private static bool MatchesTeam(string nbaName, string registeredName)
    {
        static string Key(string name) => string.Concat(name.Where(char.IsLetterOrDigit)).ToLowerInvariant()
            .Replace("losangeles", "la", StringComparison.Ordinal);
        return Key(nbaName) == Key(registeredName);
    }

    private async Task WriteFallbackAsync(string? nbaGameId, string stage, string message, CancellationToken ct)
    {
        await fileLock.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(diagnosticFile)!);
            var row = JsonSerializer.Serialize(new { occurredAtUtc = clock.GetUtcNow(), nbaGameId, stage, message });
            await File.AppendAllTextAsync(diagnosticFile, row + Environment.NewLine, ct);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(exception, "Could not write halftime fallback diagnostics.");
        }
        finally { fileLock.Release(); }
    }
}

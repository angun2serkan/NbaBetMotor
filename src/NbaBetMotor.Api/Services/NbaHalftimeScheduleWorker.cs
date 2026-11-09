using NbaBetMotor.Application.Halftime;

namespace NbaBetMotor.Api.Services;

public sealed class NbaHalftimeScheduleWorker(
    IServiceScopeFactory scopes, INbaHalftimeScheduleSource source, HalftimeScheduleHealth health,
    IConfiguration configuration, TimeProvider clock, ILogger<NbaHalftimeScheduleWorker> logger) : BackgroundService
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");
    private static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static readonly TimeSpan DisabledInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(2);
    private readonly TimeSpan refreshInterval = TimeSpan.FromMinutes(Math.Clamp(
        configuration.GetValue("Halftime:ScheduleRefreshMinutes", 30), 5, 180));

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                var interval = RetryInterval;
                try
                {
                    interval = await RefreshAsync(stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
                catch (Exception error)
                {
                    var message = $"NBA fikstürü güncellenemedi ({error.GetType().Name}).";
                    health.Failed(message);
                    logger.LogWarning("{ScheduleIssue}", message);
                }
                await Task.Delay(interval, clock, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task<TimeSpan> RefreshAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var automation = scope.ServiceProvider.GetRequiredService<IBilyonerAutomationStore>();
        if (!await automation.GetEnabledAsync(ct)) return DisabledInterval;

        var now = clock.GetUtcNow();
        health.Attempted(now);
        var local = TimeZoneInfo.ConvertTime(now, Istanbul);
        var night = DateOnly.FromDateTime(local.DateTime);
        if (local.Hour < 12) night = night.AddDays(-1);
        var from = LocalNoon(night);
        var until = LocalNoon(night.AddDays(2));

        var firstDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(from, Eastern).DateTime);
        var lastDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(until.AddTicks(-1), Eastern).DateTime);
        var dates = Enumerable.Range(firstDate.DayNumber, lastDate.DayNumber - firstDate.DayNumber + 1)
            .Select(DateOnly.FromDayNumber).ToArray();
        var read = await source.ReadAsync(dates, ct);
        var groups = read.Fixtures.Where(fixture => fixture.ScheduledStartAtUtc >= from && fixture.ScheduledStartAtUtc < until)
            .GroupBy(fixture => fixture.NbaGameId, StringComparer.Ordinal)
            .Select(group => group.Distinct().ToArray()).ToArray();
        var fixtures = groups.Where(group => group.Length == 1).Select(group => group[0]).ToArray();

        if (!await automation.GetEnabledAsync(ct)) return DisabledInterval;
        await scope.ServiceProvider.GetRequiredService<IHalftimeScheduleStore>().ImportAsync(fixtures, ct);
        if ((read.Issue ?? (groups.Any(group => group.Length > 1) ? "NBA fikstüründe çelişen maçlar atlandı." : null)) is { } issue)
        {
            health.Failed(issue);
            logger.LogWarning("{ScheduleIssue}", issue);
            return RetryInterval;
        }

        health.Succeeded(clock.GetUtcNow(), fixtures.Length);
        logger.LogInformation("NBA halftime schedule refreshed for {Night}, {Count} fixtures.", night, fixtures.Length);
        return refreshInterval;
    }

    private static DateTimeOffset LocalNoon(DateOnly date) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(12, 0)), Istanbul);
}

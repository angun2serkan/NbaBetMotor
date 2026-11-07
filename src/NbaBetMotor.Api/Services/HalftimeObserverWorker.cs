namespace NbaBetMotor.Api.Services;

public sealed class HalftimeObserverWorker(ILogger<HalftimeObserverWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));

        do
        {
            logger.LogInformation("Halftime observer tick");
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

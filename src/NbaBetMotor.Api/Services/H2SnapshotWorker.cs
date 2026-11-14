using NbaBetMotor.Infrastructure.H2MinutesSnapshots;

namespace NbaBetMotor.Api.Services;

public sealed class H2SnapshotWorker(IServiceScopeFactory scopes, ILogger<H2SnapshotWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<R03SnapshotBuilder>().ProcessNextAsync(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError(e, "R03 snapshot worker could not finish processing"); }
            await Task.Delay(TimeSpan.FromSeconds(4), stoppingToken);
        }
    }
}

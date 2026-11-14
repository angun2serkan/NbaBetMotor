using NbaBetMotor.Infrastructure.H2TrendAnalysis;

namespace NbaBetMotor.Api.Services;

public sealed class H2TrendAnalysisWorker(IServiceScopeFactory scopes, ILogger<H2TrendAnalysisWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<H2TrendAnalysisBuilder>().ProcessNextAsync(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError(e, "R05 analysis worker could not finish processing"); }
            await Task.Delay(TimeSpan.FromSeconds(4), stoppingToken);
        }
    }
}

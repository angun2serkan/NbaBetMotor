using NbaBetMotor.Infrastructure.H2RoleAnalysis;

namespace NbaBetMotor.Api.Services;

public sealed class H2RoleAnalysisWorker(IServiceScopeFactory scopes, ILogger<H2RoleAnalysisWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<H2RoleAnalysisBuilder>().ProcessNextAsync(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) { logger.LogError(e, "R04 analysis worker could not finish processing"); }
            await Task.Delay(TimeSpan.FromSeconds(4), stoppingToken);
        }
    }
}

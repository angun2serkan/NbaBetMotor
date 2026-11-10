using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Api.Services;

public sealed class SecondHalfMinutesRunWorker(IServiceScopeFactory scopes, ILogger<SecondHalfMinutesRunWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<ISecondHalfMinutesRunProcessor>();
                if (await processor.ProcessNextAsync(stoppingToken)) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception e) when (e is not OutOfMemoryException and not AccessViolationException)
            {
                logger.LogWarning("Second-half minutes worker unavailable. ErrorType={ErrorType}.", e.GetType().Name);
            }

            try { await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }
}

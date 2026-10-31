using System.Data;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using Npgsql;

namespace NbaBetMotor.Api.Services;

/// <summary>One shared leader runs explicit annual/daily/historical requests; no timer creates production jobs.</summary>
public sealed class DailyCardJobWorker(IServiceScopeFactory scopes, NpgsqlDataSource dataSource,
    ILogger<DailyCardJobWorker> logger) : BackgroundService
{
    private volatile bool _ready;
    public bool IsReady => _ready;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var connection = await dataSource.OpenConnectionAsync(stoppingToken);
                await using var claim = new NpgsqlCommand("SELECT pg_try_advisory_lock(186872682, 1)", connection);
                if (await claim.ExecuteScalarAsync(stoppingToken) is not true)
                {
                    await Task.Delay(3000, stoppingToken);
                    continue;
                }
                using var ownership = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                var monitor = MonitorLeaseAsync(connection, ownership);
                try
                {
                    using (var scope = scopes.CreateScope())
                    {
                        await scope.ServiceProvider.GetRequiredService<IAnnualCardJobProcessor>().RecoverAsync(ownership.Token);
                        await scope.ServiceProvider.GetRequiredService<IDailyCardJobProcessor>().RecoverAsync(ownership.Token);
                        await scope.ServiceProvider.GetRequiredService<IHistoricalDatasetJobProcessor>().RecoverAsync(ownership.Token);
                    }
                    _ready = true;
                    while (!ownership.IsCancellationRequested)
                    {
                        using var scope = scopes.CreateScope();
                        var id = await scope.ServiceProvider.GetRequiredService<IAnnualCardJobProcessor>().ProcessNextAsync(ownership.Token);
                        if (!id.HasValue)
                            id = await scope.ServiceProvider.GetRequiredService<IDailyCardJobProcessor>().ProcessNextAsync(ownership.Token);
                        if (!id.HasValue)
                            id = await scope.ServiceProvider.GetRequiredService<IHistoricalDatasetJobProcessor>().ProcessNextAsync(ownership.Token);
                        // Finalize prepared data on every turn, including turns that found new production work.
                        var published = await scope.ServiceProvider.GetRequiredService<IHistoricalDatasetPublicationProcessor>()
                            .ProcessNextAsync(ownership.Token);
                        if (!id.HasValue && !published.HasValue) await Task.Delay(500, ownership.Token);
                    }
                }
                finally
                {
                    _ready = false;
                    ownership.Cancel();
                    await monitor;
                    if (connection.State == ConnectionState.Open)
                    {
                        using var releaseTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                        await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(186872682, 1)", connection);
                        await release.ExecuteScalarAsync(releaseTimeout.Token);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
            {
                _ready = false;
                logger.LogWarning("Daily card worker unavailable. ErrorType={ErrorType}.", exception.GetType().Name);
                try { await Task.Delay(3000, stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
        _ready = false;
    }

    private async Task MonitorLeaseAsync(NpgsqlConnection connection, CancellationTokenSource ownership)
    {
        try
        {
            while (!ownership.IsCancellationRequested)
            {
                await Task.Delay(1000, ownership.Token);
                await using var probe = new NpgsqlCommand("SELECT 1", connection) { CommandTimeout = 3 };
                await probe.ExecuteScalarAsync(ownership.Token);
            }
        }
        catch (OperationCanceledException) when (ownership.IsCancellationRequested) { }
        catch (Exception exception) when (exception is not OutOfMemoryException and not AccessViolationException)
        {
            _ready = false;
            logger.LogWarning("Daily card worker lost its lease connection. ErrorType={ErrorType}.", exception.GetType().Name);
            ownership.Cancel();
        }
    }
}

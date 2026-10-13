using NbaBetMotor.Application.Abstractions.DataAccess;

namespace NbaBetMotor.Api.Services;

public sealed class DatabaseStartupCheckService : IHostedService
{
    private readonly IDatabaseConnectionChecker _connectionChecker;

    public DatabaseStartupCheckService(IDatabaseConnectionChecker connectionChecker)
    {
        _connectionChecker = connectionChecker;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // The checker logs both outcomes. A failed check keeps the API available
        // so /health/database can report the outage and later recovery.
        await _connectionChecker.CheckAsync(cancellationToken);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

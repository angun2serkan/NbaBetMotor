namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IDatabaseConnectionChecker
{
    Task<DatabaseConnectionStatus> CheckAsync(CancellationToken cancellationToken = default);
}


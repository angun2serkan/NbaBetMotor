namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IUnitOfWork
{
    /// <summary>
    /// Executes repository operations in one transaction. An exception or cancellation
    /// rolls back every write. Use repositories from the same dependency-injection scope
    /// and await operations sequentially; nested transactions are not supported.
    /// </summary>
    Task ExecuteAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default);
}

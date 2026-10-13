using NbaBetMotor.Application.Abstractions.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class PostgresSession : IUnitOfWork
{
    private readonly NpgsqlDataSource _dataSource;
    private NpgsqlConnection? _connection;
    private NpgsqlTransaction? _transaction;
    private int _executing;

    public PostgresSession(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public NpgsqlCommand CreateCommand(string sql) => _connection is null
        ? _dataSource.CreateCommand(sql)
        : new NpgsqlCommand(sql, _connection, _transaction);

    public async Task ExecuteAsync(
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(operation);
        if (Interlocked.CompareExchange(ref _executing, 1, 0) != 0)
        {
            throw new InvalidOperationException("Nested or concurrent transactions in one scope are not supported.");
        }

        try
        {
            await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            _connection = connection;
            _transaction = transaction;
            try
            {
                await operation(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);
            }
            finally
            {
                _transaction = null;
                _connection = null;
            }
            // Disposing an uncommitted transaction also rolls back on exceptions or cancellation.
        }
        finally
        {
            Volatile.Write(ref _executing, 0);
        }
    }
}

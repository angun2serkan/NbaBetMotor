using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Application.Abstractions.DataAccess;
using Npgsql;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class PostgresSession(NbaDbContext context) : IUnitOfWork
{
    private int _executing;
    public NbaDbContext Context { get; } = context;

    // Raw scraper SQL uses the same connection and transaction as EF operations.
    public async Task<NpgsqlCommand> CreateCommandAsync(string sql, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Context.Database.GetDbConnection().State != ConnectionState.Open)
            await Context.Database.OpenConnectionAsync(cancellationToken);
        return new NpgsqlCommand(sql, (NpgsqlConnection)Context.Database.GetDbConnection(),
            Context.Database.CurrentTransaction?.GetDbTransaction() as NpgsqlTransaction);
    }

    public async Task ExecuteAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(operation);
        if (Interlocked.CompareExchange(ref _executing, 1, 0) != 0)
            throw new InvalidOperationException("Nested or concurrent transactions in one scope are not supported.");
        try
        {
            await using var transaction = await Context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                await operation(cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                throw;
            }
            finally
            {
                Context.ChangeTracker.Clear();
            }
        }
        finally
        {
            Volatile.Write(ref _executing, 0);
        }
    }
}

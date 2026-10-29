using NbaBetMotor.Application.PlayerCards.Generation;
using Npgsql;

namespace NbaBetMotor.Infrastructure.PlayerCards;

/// <summary>Dedicated connection keeps a session lock across the batch's independent store transactions.</summary>
public sealed class PostgresSeasonCardGenerationLease(NpgsqlDataSource dataSource) : ISeasonCardGenerationLease
{
    public async Task<IAsyncDisposable?> TryAcquireAsync(int seasonEndYear, CancellationToken cancellationToken = default)
    {
        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(186872681, @season)", connection);
            command.Parameters.AddWithValue("season", seasonEndYear);
            if (await command.ExecuteScalarAsync(cancellationToken) is true) return new Ownership(connection, seasonEndYear);
            await connection.DisposeAsync();
            return null;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private sealed class Ownership(NpgsqlConnection connection, int year) : IAsyncDisposable
    {
        private bool _disposed;

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                await using var command = new NpgsqlCommand("SELECT pg_advisory_unlock(186872681, @season)", connection);
                command.Parameters.AddWithValue("season", year);
                await command.ExecuteScalarAsync(CancellationToken.None);
            }
            finally { await connection.DisposeAsync(); }
        }
    }
}

using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal abstract class PostgresRepository
{
    private readonly PostgresSession _session;

    protected PostgresRepository(PostgresSession session)
    {
        _session = session;
    }

    protected async Task<IReadOnlyList<T>> QueryAsync<T>(
        string sql,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken,
        params NpgsqlParameter[] parameters)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var command = _session.CreateCommand(sql);
        command.Parameters.AddRange(parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var results = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(map(reader));
        }
        return results;
    }

    protected async Task<T?> QuerySingleAsync<T>(
        string sql,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken,
        params NpgsqlParameter[] parameters) where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var command = _session.CreateCommand(sql);
        command.Parameters.AddRange(parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? map(reader) : null;
    }

    protected async Task<T> SaveAsync<T>(
        string sql,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken,
        params NpgsqlParameter[] parameters) where T : class
    {
        return await QuerySingleAsync(sql, map, cancellationToken, parameters)
            ?? throw new KeyNotFoundException("The requested database row was not found.");
    }

    protected static NpgsqlParameter Parameter(NpgsqlDbType type, object? value) => new()
    {
        NpgsqlDbType = type,
        Value = value is DateTimeOffset timestamp ? timestamp.ToUniversalTime() : value ?? DBNull.Value
    };

    protected static T? ReadNullable<T>(NpgsqlDataReader reader, int ordinal) where T : struct =>
        reader.IsDBNull(ordinal) ? null : reader.GetFieldValue<T>(ordinal);

    protected static string? ReadNullableString(NpgsqlDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
}

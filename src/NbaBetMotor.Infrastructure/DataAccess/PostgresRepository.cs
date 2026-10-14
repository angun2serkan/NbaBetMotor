using System.Data.Common;
using System.Runtime.ExceptionServices;
using Microsoft.EntityFrameworkCore;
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

    protected NbaDbContext Db => _session.Context;

    protected static async Task<IReadOnlyList<T>> ReadAsync<T>(IQueryable<T> query, CancellationToken cancellationToken) =>
        await query.ToListAsync(cancellationToken);

    protected async Task<T> InsertAsync<T>(T entity, CancellationToken cancellationToken) where T : class
    {
        Db.Add(entity);
        try
        {
            await SaveChangesAsync(cancellationToken);
            return entity;
        }
        finally { Db.ChangeTracker.Clear(); }
    }

    protected async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try { await Db.SaveChangesAsync(cancellationToken); }
        catch (DbUpdateException exception) when (exception.InnerException is DbException databaseException)
        {
            // Scrape errors retain their SQLSTATE and stay independent of EF in Application.
            ExceptionDispatchInfo.Capture(databaseException).Throw();
            throw;
        }
    }

    protected async Task<IReadOnlyList<T>> QueryAsync<T>(
        string sql,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken,
        params NpgsqlParameter[] parameters)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var command = await _session.CreateCommandAsync(sql, cancellationToken);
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
        await using var command = await _session.CreateCommandAsync(sql, cancellationToken);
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

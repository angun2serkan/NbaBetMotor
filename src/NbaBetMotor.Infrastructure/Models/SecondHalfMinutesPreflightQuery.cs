using System.Text.Json;
using NbaBetMotor.Application.Models;
using Npgsql;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed class SecondHalfMinutesPreflightQuery(NpgsqlDataSource dataSource) : ISecondHalfMinutesPreflight
{
    private const string ResourceName = "SecondHalfMinutesPreflight.sql";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly Lazy<string> Query = new(ReadQuery);

    public async Task<SecondHalfMinutesPreflightReport> ReadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
            await readOnly.ExecuteNonQueryAsync(cancellationToken);

        var games = new List<SecondHalfMinutesPreflightGame>();
        await using var command = new NpgsqlCommand(Query.Value, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            games.Add(JsonSerializer.Deserialize<SecondHalfMinutesPreflightGame>(reader.GetString(0), JsonOptions)
                ?? throw new InvalidOperationException("The preflight query returned an empty game record."));

        return new SecondHalfMinutesPreflightReport(2024, 1,
            "89ffa6eb083fa2fed7b31edc5d9fdd76777aa0f2e7653e7ebdc96807c58fbd26", 10, games);
    }

    private static string ReadQuery()
    {
        using var resource = typeof(SecondHalfMinutesPreflightQuery).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded preflight query {ResourceName} is missing.");
        using var reader = new StreamReader(resource);
        var sql = reader.ReadToEnd().TrimEnd().TrimEnd(';');
        return $"SELECT row_to_json(preflight)::text FROM ({sql}\n) preflight ORDER BY game_date, game_id";
    }
}

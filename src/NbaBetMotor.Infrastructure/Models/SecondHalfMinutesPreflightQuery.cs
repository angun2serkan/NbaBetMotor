using System.Text.Json;
using NbaBetMotor.Application.Models;
using Npgsql;

namespace NbaBetMotor.Infrastructure.Models;

internal sealed class SecondHalfMinutesPreflightQuery(NpgsqlDataSource dataSource) : ISecondHalfMinutesPreflight
{
    private const string ResourceName = "SecondHalfMinutesPreflight.sql";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    private static readonly Lazy<string> Query = new(ReadQuery);

    public Task<SecondHalfMinutesPreflightReport> ReadAsync(CancellationToken cancellationToken) =>
        ReadAsync(SecondHalfMinutesPilot.SeasonEndYear, cancellationToken);

    public async Task<SecondHalfMinutesPreflightReport> ReadAsync(int seasonEndYear, CancellationToken cancellationToken)
    {
        var season = SecondHalfMinutesReferenceSeason.ForYear(seasonEndYear);
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", connection, transaction))
            await readOnly.ExecuteNonQueryAsync(cancellationToken);

        var games = new List<SecondHalfMinutesPreflightGame>();
        await using var command = new NpgsqlCommand(Query.Value, connection, transaction);
        command.Parameters.AddWithValue("year", season.EndYear);
        command.Parameters.AddWithValue("dataset", season.DatasetId);
        command.Parameters.AddWithValue("publication", season.AnnualPublicationId);
        command.Parameters.AddWithValue("start", season.FromDate);
        command.Parameters.AddWithValue("end", season.ToDate);
        command.Parameters.AddWithValue("manifest", season.ManifestHash);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            games.Add(JsonSerializer.Deserialize<SecondHalfMinutesPreflightGame>(reader.GetString(0), JsonOptions)
                ?? throw new InvalidOperationException("The preflight query returned an empty game record."));

        return new SecondHalfMinutesPreflightReport(season.EndYear, season.DatasetId, season.ManifestHash, 10, games);
    }

    private static string ReadQuery()
    {
        using var resource = typeof(SecondHalfMinutesPreflightQuery).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded preflight query {ResourceName} is missing.");
        using var reader = new StreamReader(resource);
        var sql = reader.ReadToEnd().TrimEnd().TrimEnd(';');
        const string begin = "/* fixed_scope_begin */";
        const string end = "/* fixed_scope_end */";
        var startIndex = sql.IndexOf(begin, StringComparison.Ordinal);
        var endIndex = sql.IndexOf(end, StringComparison.Ordinal);
        if (startIndex < 0 || endIndex <= startIndex) throw new InvalidOperationException("Preflight scope markers are missing.");
        sql = sql[..startIndex] + """
            SELECT @year AS end_year, @dataset AS dataset_id, @publication AS publication_id,
                   @start AS from_date, @end AS to_date, @manifest AS manifest_hash
            """ + sql[(endIndex + end.Length)..];
        return $"SELECT row_to_json(preflight)::text FROM ({sql}\n) preflight ORDER BY game_date, game_id";
    }
}

using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class ScrapeRunRepository : PostgresRepository, IScrapeRunRepository
{
    public ScrapeRunRepository(PostgresSession session) : base(session)
    {
    }

    public Task<ScrapeRun?> GetByIdAsync(long runId, CancellationToken cancellationToken = default) =>
        QuerySingleAsync(
            """
            SELECT run_id, mode, started_at, finished_at, status, parser_version, error_text
            FROM nba.scrape_runs
            WHERE run_id = $1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, runId));

    public Task<IReadOnlyList<ScrapeRun>> GetRunningAsync(CancellationToken cancellationToken = default) =>
        QueryAsync(
            """
            SELECT run_id, mode, started_at, finished_at, status, parser_version, error_text
            FROM nba.scrape_runs WHERE status = 'running'
            ORDER BY started_at, run_id;
            """,
            Map, cancellationToken);

    public Task<IReadOnlyList<ScrapeRun>> GetRecentAsync(
        int limit = 100, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);

        return QueryAsync(
            """
            SELECT run_id, mode, started_at, finished_at, status, parser_version, error_text
            FROM nba.scrape_runs
            ORDER BY started_at DESC, run_id DESC
            LIMIT $1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Integer, limit));
    }

    public Task<ScrapeRun> AddAsync(ScrapeRun run, CancellationToken cancellationToken = default)
    {
        Validate(run);

        return SaveAsync(
            """
            INSERT INTO nba.scrape_runs (mode, finished_at, status, parser_version, error_text)
            VALUES ($1, $2, $3, $4, $5)
            RETURNING run_id, mode, started_at, finished_at, status, parser_version, error_text;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Text, run.Mode),
            Parameter(NpgsqlDbType.TimestampTz, run.FinishedAt),
            Parameter(NpgsqlDbType.Text, run.Status),
            Parameter(NpgsqlDbType.Text, run.ParserVersion),
            Parameter(NpgsqlDbType.Text, run.ErrorText));
    }

    public async Task<ScrapeRun> UpdateAsync(ScrapeRun run, CancellationToken cancellationToken = default)
    {
        Validate(run);

        return await QuerySingleAsync(
            """
            UPDATE nba.scrape_runs
            SET mode = $2, finished_at = $3, status = $4, parser_version = $5, error_text = $6
            WHERE run_id = $1
            RETURNING run_id, mode, started_at, finished_at, status, parser_version, error_text;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, run.RunId),
            Parameter(NpgsqlDbType.Text, run.Mode),
            Parameter(NpgsqlDbType.TimestampTz, run.FinishedAt),
            Parameter(NpgsqlDbType.Text, run.Status),
            Parameter(NpgsqlDbType.Text, run.ParserVersion),
            Parameter(NpgsqlDbType.Text, run.ErrorText))
            ?? throw new KeyNotFoundException($"Scrape run {run.RunId} was not found.");
    }

    private static void Validate(ScrapeRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(run.Mode);
        ArgumentException.ThrowIfNullOrWhiteSpace(run.Status);
        ArgumentException.ThrowIfNullOrWhiteSpace(run.ParserVersion);
    }

    private static ScrapeRun Map(NpgsqlDataReader reader) => new()
    {
        RunId = reader.GetInt64(0),
        Mode = reader.GetString(1),
        StartedAt = reader.GetFieldValue<DateTimeOffset>(2),
        FinishedAt = ReadNullable<DateTimeOffset>(reader, 3),
        Status = reader.GetString(4),
        ParserVersion = reader.GetString(5),
        ErrorText = ReadNullableString(reader, 6)
    };
}

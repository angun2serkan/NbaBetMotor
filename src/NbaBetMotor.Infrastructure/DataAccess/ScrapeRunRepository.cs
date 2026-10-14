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
            SELECT run_id, mode, started_at, finished_at, status, parser_version, error_text, season_end_year, from_date, to_date, force_refresh, target_game_keys, parent_run_id, history_inferred
            FROM nba.scrape_runs
            WHERE run_id = $1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, runId));

    public Task<IReadOnlyList<ScrapeRun>> GetRunningAsync(CancellationToken cancellationToken = default) =>
        QueryAsync(
            """
            SELECT run_id, mode, started_at, finished_at, status, parser_version, error_text, season_end_year, from_date, to_date, force_refresh, target_game_keys, parent_run_id, history_inferred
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
            SELECT run_id, mode, started_at, finished_at, status, parser_version, error_text, season_end_year, from_date, to_date, force_refresh, target_game_keys, parent_run_id, history_inferred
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
            INSERT INTO nba.scrape_runs (mode, finished_at, status, parser_version, error_text, season_end_year, from_date, to_date, force_refresh, target_game_keys, parent_run_id, history_inferred)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)
            RETURNING run_id, mode, started_at, finished_at, status, parser_version, error_text, season_end_year, from_date, to_date, force_refresh, target_game_keys, parent_run_id, history_inferred;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Text, run.Mode),
            Parameter(NpgsqlDbType.TimestampTz, run.FinishedAt),
            Parameter(NpgsqlDbType.Text, run.Status),
            Parameter(NpgsqlDbType.Text, run.ParserVersion),
            Parameter(NpgsqlDbType.Text, run.ErrorText),
            Parameter(NpgsqlDbType.Smallint, run.SeasonEndYear), Parameter(NpgsqlDbType.Date, run.FromDate),
            Parameter(NpgsqlDbType.Date, run.ToDate), Parameter(NpgsqlDbType.Boolean, run.ForceRefresh),
            Parameter(NpgsqlDbType.Array | NpgsqlDbType.Text, run.TargetGameKeys), Parameter(NpgsqlDbType.Bigint, run.ParentRunId),
            Parameter(NpgsqlDbType.Boolean, run.HistoryInferred));
    }

    public async Task<ScrapeRun> UpdateAsync(ScrapeRun run, CancellationToken cancellationToken = default)
    {
        Validate(run);

        return await QuerySingleAsync(
            """
            UPDATE nba.scrape_runs
            SET mode = $2, finished_at = $3, status = $4, parser_version = $5, error_text = $6,
                season_end_year = $7, from_date = $8, to_date = $9, force_refresh = $10,
                target_game_keys = $11, parent_run_id = $12, history_inferred = $13
            WHERE run_id = $1
            RETURNING run_id, mode, started_at, finished_at, status, parser_version, error_text, season_end_year, from_date, to_date, force_refresh, target_game_keys, parent_run_id, history_inferred;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, run.RunId),
            Parameter(NpgsqlDbType.Text, run.Mode),
            Parameter(NpgsqlDbType.TimestampTz, run.FinishedAt),
            Parameter(NpgsqlDbType.Text, run.Status),
            Parameter(NpgsqlDbType.Text, run.ParserVersion),
            Parameter(NpgsqlDbType.Text, run.ErrorText),
            Parameter(NpgsqlDbType.Smallint, run.SeasonEndYear), Parameter(NpgsqlDbType.Date, run.FromDate),
            Parameter(NpgsqlDbType.Date, run.ToDate), Parameter(NpgsqlDbType.Boolean, run.ForceRefresh),
            Parameter(NpgsqlDbType.Array | NpgsqlDbType.Text, run.TargetGameKeys), Parameter(NpgsqlDbType.Bigint, run.ParentRunId),
            Parameter(NpgsqlDbType.Boolean, run.HistoryInferred))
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
        ErrorText = ReadNullableString(reader, 6),
        SeasonEndYear = ReadNullable<short>(reader, 7),
        FromDate = ReadNullable<DateOnly>(reader, 8),
        ToDate = ReadNullable<DateOnly>(reader, 9),
        ForceRefresh = reader.GetBoolean(10),
        TargetGameKeys = reader.IsDBNull(11) ? null : reader.GetFieldValue<string[]>(11),
        ParentRunId = ReadNullable<long>(reader, 12),
        HistoryInferred = reader.GetBoolean(13)
    };
}

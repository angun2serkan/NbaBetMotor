using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;
using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class ScrapeRunRepository : PostgresRepository, IScrapeRunRepository
{
    public ScrapeRunRepository(PostgresSession session) : base(session)
    {
    }

    public Task<ScrapeRun?> GetByIdAsync(long runId, CancellationToken cancellationToken = default) =>
        Db.ScrapeRuns.SingleOrDefaultAsync(x => x.RunId == runId, cancellationToken);
    public Task<IReadOnlyList<ScrapeRun>> GetRunningAsync(CancellationToken cancellationToken = default) =>
        GetRunningByJobTypeAsync(ScrapeJobTypes.BoxScores, cancellationToken);

    public Task<IReadOnlyList<ScrapeRun>> GetAllRunningAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(Db.ScrapeRuns.Where(x => x.Status == "running").OrderBy(x => x.StartedAt).ThenBy(x => x.RunId), cancellationToken);

    public Task<IReadOnlyList<ScrapeRun>> GetRunningByJobTypeAsync(string jobType, CancellationToken cancellationToken = default)
    {
        ValidateJobType(jobType);
        return ReadAsync(Db.ScrapeRuns.Where(x => x.Status == "running" && x.JobType == jobType)
            .OrderBy(x => x.StartedAt).ThenBy(x => x.RunId), cancellationToken);
    }

    public Task<IReadOnlyList<ScrapeRun>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default)
        => GetRecentByJobTypeAsync(ScrapeJobTypes.BoxScores, limit, cancellationToken);

    public Task<IReadOnlyList<ScrapeRun>> GetRecentByJobTypeAsync(string jobType, int limit = 100, CancellationToken cancellationToken = default)
    {
        ValidateJobType(jobType);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        return ReadAsync(Db.ScrapeRuns.Where(x => x.JobType == jobType).OrderByDescending(x => x.StartedAt).ThenByDescending(x => x.RunId).Take(limit), cancellationToken);
    }

    public Task<ScrapeRun> AddAsync(ScrapeRun run, CancellationToken cancellationToken = default)
    {
        Validate(run);

        return SaveAsync(
            """
            INSERT INTO nba.scrape_runs (mode, finished_at, status, parser_version, error_text, season_end_year, from_date, to_date, force_refresh, target_game_keys, parent_run_id, history_inferred, job_type, provider, source_game_url)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15)
            RETURNING run_id, mode, started_at, finished_at, status, parser_version, error_text, season_end_year, from_date, to_date, force_refresh, target_game_keys, parent_run_id, history_inferred, job_type, provider, source_game_url;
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
            Parameter(NpgsqlDbType.Boolean, run.HistoryInferred), Parameter(NpgsqlDbType.Text, run.JobType), Parameter(NpgsqlDbType.Text, run.Provider), Parameter(NpgsqlDbType.Text, run.SourceGameUrl));
    }

    public async Task<ScrapeRun> UpdateAsync(ScrapeRun run, CancellationToken cancellationToken = default)
    {
        Validate(run);

        return await QuerySingleAsync(
            """
            UPDATE nba.scrape_runs
            SET mode = $2, finished_at = $3, status = $4, parser_version = $5, error_text = $6,
                season_end_year = $7, from_date = $8, to_date = $9, force_refresh = $10,
                target_game_keys = $11, parent_run_id = $12, history_inferred = $13, job_type = $14, provider = $15, source_game_url = $16
            WHERE run_id = $1
            RETURNING run_id, mode, started_at, finished_at, status, parser_version, error_text, season_end_year, from_date, to_date, force_refresh, target_game_keys, parent_run_id, history_inferred, job_type, provider, source_game_url;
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
            Parameter(NpgsqlDbType.Boolean, run.HistoryInferred), Parameter(NpgsqlDbType.Text, run.JobType), Parameter(NpgsqlDbType.Text, run.Provider), Parameter(NpgsqlDbType.Text, run.SourceGameUrl))
            ?? throw new KeyNotFoundException($"Scrape run {run.RunId} was not found.");
    }

    private static void Validate(ScrapeRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentException.ThrowIfNullOrWhiteSpace(run.Mode);
        ArgumentException.ThrowIfNullOrWhiteSpace(run.Status);
        ArgumentException.ThrowIfNullOrWhiteSpace(run.ParserVersion);
        ValidateJobType(run.JobType);
        if (!SourceProviders.IsKnown(run.Provider)) throw new ArgumentException("Unknown source provider.");
    }

    private static void ValidateJobType(string jobType)
    {
        if (jobType is not (ScrapeJobTypes.BoxScores or ScrapeJobTypes.DepthCharts))
            throw new ArgumentException("Unknown scrape job type.", nameof(jobType));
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
        HistoryInferred = reader.GetBoolean(13),
        JobType = reader.GetString(14),
        Provider = reader.GetString(15),
        SourceGameUrl = ReadNullableString(reader, 16)
    };
}

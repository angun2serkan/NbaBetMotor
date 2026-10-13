using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class SeasonRepository : PostgresRepository, ISeasonRepository
{
    public SeasonRepository(PostgresSession session) : base(session)
    {
    }

    public Task<IReadOnlyList<Season>> GetAllAsync(CancellationToken cancellationToken = default) =>
        QueryAsync(
            """
            SELECT season_id, start_year, end_year, label,
                   regular_season_start, regular_season_end
            FROM nba.seasons
            ORDER BY end_year DESC;
            """, MapSeason, cancellationToken);

    public Task<Season?> GetByEndYearAsync(
        short endYear,
        CancellationToken cancellationToken = default) =>
        QuerySingleAsync(
            """
            SELECT season_id, start_year, end_year, label,
                   regular_season_start, regular_season_end
            FROM nba.seasons
            WHERE end_year = $1;
            """, MapSeason, cancellationToken, Parameter(NpgsqlDbType.Smallint, endYear));

    public Task<Season> UpsertAsync(
        Season season,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(season);
        ArgumentException.ThrowIfNullOrWhiteSpace(season.Label);

        return SaveAsync(
            """
            INSERT INTO nba.seasons AS existing
                (start_year, end_year, label, regular_season_start, regular_season_end)
            VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (end_year) DO UPDATE SET
                start_year = EXCLUDED.start_year,
                label = EXCLUDED.label,
                regular_season_start = COALESCE(EXCLUDED.regular_season_start, existing.regular_season_start),
                regular_season_end = COALESCE(EXCLUDED.regular_season_end, existing.regular_season_end)
            RETURNING season_id, start_year, end_year, label,
                      regular_season_start, regular_season_end;
            """, MapSeason, cancellationToken,
            Parameter(NpgsqlDbType.Smallint, season.StartYear),
            Parameter(NpgsqlDbType.Smallint, season.EndYear),
            Parameter(NpgsqlDbType.Text, season.Label),
            Parameter(NpgsqlDbType.Date, season.RegularSeasonStart),
            Parameter(NpgsqlDbType.Date, season.RegularSeasonEnd));
    }

    private static Season MapSeason(NpgsqlDataReader reader) => new()
    {
        SeasonId = reader.GetInt64(0),
        StartYear = reader.GetInt16(1),
        EndYear = reader.GetInt16(2),
        Label = reader.GetString(3),
        RegularSeasonStart = reader.IsDBNull(4) ? null : reader.GetFieldValue<DateOnly>(4),
        RegularSeasonEnd = reader.IsDBNull(5) ? null : reader.GetFieldValue<DateOnly>(5)
    };
}

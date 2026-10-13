using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class TeamSeasonRepository : PostgresRepository, ITeamSeasonRepository
{
    public TeamSeasonRepository(PostgresSession session) : base(session)
    {
    }

    public Task<IReadOnlyList<TeamSeason>> GetBySeasonAsync(long seasonId, CancellationToken cancellationToken = default) =>
        QueryAsync(
            """
            SELECT team_season_id, season_id, franchise_id, bref_code, name,
                   city, conference, division, source_url
            FROM nba.team_seasons
            WHERE season_id = $1
            ORDER BY name, team_season_id;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, seasonId));

    public Task<TeamSeason?> GetByIdAsync(long teamSeasonId, CancellationToken cancellationToken = default) =>
        QuerySingleAsync(
            """
            SELECT team_season_id, season_id, franchise_id, bref_code, name,
                   city, conference, division, source_url
            FROM nba.team_seasons
            WHERE team_season_id = $1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, teamSeasonId));

    public Task<TeamSeason?> GetByCodeAsync(
        long seasonId, string brefCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brefCode);

        return QuerySingleAsync(
            """
            SELECT team_season_id, season_id, franchise_id, bref_code, name,
                   city, conference, division, source_url
            FROM nba.team_seasons
            WHERE season_id = $1 AND bref_code = $2;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, seasonId),
            Parameter(NpgsqlDbType.Text, brefCode));
    }

    public Task<TeamSeason?> GetLatestByCodeAsync(string brefCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brefCode);
        return QuerySingleAsync(
            """
            SELECT team_season_id, season_id, franchise_id, bref_code, name,
                   city, conference, division, source_url
            FROM nba.team_seasons
            WHERE bref_code = $1
            ORDER BY (SELECT s.end_year FROM nba.seasons s WHERE s.season_id = team_seasons.season_id) DESC LIMIT 1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Text, brefCode));
    }

    public Task<TeamSeason> UpsertAsync(TeamSeason teamSeason, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(teamSeason);
        ArgumentException.ThrowIfNullOrWhiteSpace(teamSeason.BrefCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(teamSeason.Name);

        return SaveAsync(
            """
            INSERT INTO nba.team_seasons AS existing
                (season_id, franchise_id, bref_code, name, city, conference, division, source_url)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
            ON CONFLICT (season_id, franchise_id) DO UPDATE SET
                bref_code = EXCLUDED.bref_code,
                name = EXCLUDED.name,
                city = COALESCE(EXCLUDED.city, existing.city),
                conference = COALESCE(EXCLUDED.conference, existing.conference),
                division = COALESCE(EXCLUDED.division, existing.division),
                source_url = COALESCE(EXCLUDED.source_url, existing.source_url)
            RETURNING team_season_id, season_id, franchise_id, bref_code, name,
                      city, conference, division, source_url;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, teamSeason.SeasonId),
            Parameter(NpgsqlDbType.Bigint, teamSeason.FranchiseId),
            Parameter(NpgsqlDbType.Text, teamSeason.BrefCode),
            Parameter(NpgsqlDbType.Text, teamSeason.Name),
            Parameter(NpgsqlDbType.Text, teamSeason.City),
            Parameter(NpgsqlDbType.Text, teamSeason.Conference),
            Parameter(NpgsqlDbType.Text, teamSeason.Division),
            Parameter(NpgsqlDbType.Text, teamSeason.SourceUrl));
    }

    private static TeamSeason Map(NpgsqlDataReader reader) => new()
    {
        TeamSeasonId = reader.GetInt64(0),
        SeasonId = reader.GetInt64(1),
        FranchiseId = reader.GetInt64(2),
        BrefCode = reader.GetString(3),
        Name = reader.GetString(4),
        City = ReadNullableString(reader, 5),
        Conference = ReadNullableString(reader, 6),
        Division = ReadNullableString(reader, 7),
        SourceUrl = ReadNullableString(reader, 8)
    };
}

using Microsoft.EntityFrameworkCore;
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
        ReadAsync(Db.TeamSeasons.Where(x => x.SeasonId == seasonId).OrderBy(x => x.Name).ThenBy(x => x.TeamSeasonId), cancellationToken);
    public Task<TeamSeason?> GetByIdAsync(long teamSeasonId, CancellationToken cancellationToken = default) =>
        Db.TeamSeasons.SingleOrDefaultAsync(x => x.TeamSeasonId == teamSeasonId, cancellationToken);
    public Task<TeamSeason?> GetByCodeAsync(long seasonId, string brefCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brefCode);
        return Db.TeamSeasons.SingleOrDefaultAsync(x => x.SeasonId == seasonId && x.BrefCode == brefCode, cancellationToken);
    }
    public Task<TeamSeason?> GetLatestByCodeAsync(string brefCode, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brefCode);
        return (from team in Db.TeamSeasons join season in Db.Seasons on team.SeasonId equals season.SeasonId
                where team.BrefCode == brefCode orderby season.EndYear descending select team).FirstOrDefaultAsync(cancellationToken);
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
        BrefCode = ReadNullableString(reader, 3),
        Name = reader.GetString(4),
        City = ReadNullableString(reader, 5),
        Conference = ReadNullableString(reader, 6),
        Division = ReadNullableString(reader, 7),
        SourceUrl = ReadNullableString(reader, 8)
    };
}

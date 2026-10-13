using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class TeamBoxScoreAdvancedRepository : PostgresRepository, ITeamBoxScoreAdvancedRepository
{
    private const string Columns = """
        game_id, team_season_id, scope_no, pace, efg_ratio, tov_ratio, orb_ratio, ft_per_fga,
        offensive_rating, defensive_rating, possessions_estimate, source_snapshot_id
        """;

    public TeamBoxScoreAdvancedRepository(PostgresSession session) : base(session)
    {
    }

    public Task<TeamBoxScoreAdvanced?> GetAsync(
        long gameId, long teamSeasonId, short scopeNo,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.team_box_score_advanced
            WHERE game_id = $1 AND team_season_id = $2 AND scope_no = $3;
            """;

        return QuerySingleAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId),
            Parameter(NpgsqlDbType.Bigint, teamSeasonId),
            Parameter(NpgsqlDbType.Smallint, scopeNo));
    }

    public Task<IReadOnlyList<TeamBoxScoreAdvanced>> GetByGameAsync(
        long gameId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.team_box_score_advanced
            WHERE game_id = $1
            ORDER BY game_id, team_season_id, scope_no;
            """;

        return QueryAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId));
    }

    public Task<TeamBoxScoreAdvanced> UpsertAsync(
        TeamBoxScoreAdvanced entity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            INSERT INTO nba.team_box_score_advanced ({Columns})
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12)
            ON CONFLICT (game_id, team_season_id, scope_no) DO UPDATE SET
                pace = EXCLUDED.pace,
                efg_ratio = EXCLUDED.efg_ratio,
                tov_ratio = EXCLUDED.tov_ratio,
                orb_ratio = EXCLUDED.orb_ratio,
                ft_per_fga = EXCLUDED.ft_per_fga,
                offensive_rating = EXCLUDED.offensive_rating,
                defensive_rating = EXCLUDED.defensive_rating,
                possessions_estimate = EXCLUDED.possessions_estimate,
                source_snapshot_id = EXCLUDED.source_snapshot_id
            RETURNING {Columns};
            """;

        return SaveAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, entity.GameId),
            Parameter(NpgsqlDbType.Bigint, entity.TeamSeasonId),
            Parameter(NpgsqlDbType.Smallint, entity.ScopeNo),
            Parameter(NpgsqlDbType.Numeric, entity.Pace),
            Parameter(NpgsqlDbType.Numeric, entity.EfgRatio),
            Parameter(NpgsqlDbType.Numeric, entity.TovRatio),
            Parameter(NpgsqlDbType.Numeric, entity.OrbRatio),
            Parameter(NpgsqlDbType.Numeric, entity.FtPerFga),
            Parameter(NpgsqlDbType.Numeric, entity.OffensiveRating),
            Parameter(NpgsqlDbType.Numeric, entity.DefensiveRating),
            Parameter(NpgsqlDbType.Numeric, entity.PossessionsEstimate),
            Parameter(NpgsqlDbType.Bigint, entity.SourceSnapshotId));
    }

    private static TeamBoxScoreAdvanced Map(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        TeamSeasonId = reader.GetInt64(1),
        ScopeNo = reader.GetInt16(2),
        Pace = ReadNullable<decimal>(reader, 3),
        EfgRatio = ReadNullable<decimal>(reader, 4),
        TovRatio = ReadNullable<decimal>(reader, 5),
        OrbRatio = ReadNullable<decimal>(reader, 6),
        FtPerFga = ReadNullable<decimal>(reader, 7),
        OffensiveRating = ReadNullable<decimal>(reader, 8),
        DefensiveRating = ReadNullable<decimal>(reader, 9),
        PossessionsEstimate = ReadNullable<decimal>(reader, 10),
        SourceSnapshotId = reader.GetInt64(11)
    };
}

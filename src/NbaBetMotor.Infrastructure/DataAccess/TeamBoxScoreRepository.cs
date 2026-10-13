using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class TeamBoxScoreRepository : PostgresRepository, ITeamBoxScoreRepository
{
    private const string Columns = """
        game_id, team_season_id, scope_no, seconds_played, fgm, fga, fg3m, fg3a, ftm, fta, orb,
        drb, trb, ast, stl, blk, tov, pf, pts, source_snapshot_id
        """;

    public TeamBoxScoreRepository(PostgresSession session) : base(session)
    {
    }

    public Task<TeamBoxScore?> GetAsync(
        long gameId, long teamSeasonId, short scopeNo,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.team_box_scores
            WHERE game_id = $1 AND team_season_id = $2 AND scope_no = $3;
            """;

        return QuerySingleAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId),
            Parameter(NpgsqlDbType.Bigint, teamSeasonId),
            Parameter(NpgsqlDbType.Smallint, scopeNo));
    }

    public Task<IReadOnlyList<TeamBoxScore>> GetByGameAsync(
        long gameId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.team_box_scores
            WHERE game_id = $1
            ORDER BY game_id, team_season_id, scope_no;
            """;

        return QueryAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId));
    }

    public Task<TeamBoxScore> UpsertAsync(
        TeamBoxScore entity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            INSERT INTO nba.team_box_scores ({Columns})
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20)
            ON CONFLICT (game_id, team_season_id, scope_no) DO UPDATE SET
                seconds_played = EXCLUDED.seconds_played,
                fgm = EXCLUDED.fgm,
                fga = EXCLUDED.fga,
                fg3m = EXCLUDED.fg3m,
                fg3a = EXCLUDED.fg3a,
                ftm = EXCLUDED.ftm,
                fta = EXCLUDED.fta,
                orb = EXCLUDED.orb,
                drb = EXCLUDED.drb,
                trb = EXCLUDED.trb,
                ast = EXCLUDED.ast,
                stl = EXCLUDED.stl,
                blk = EXCLUDED.blk,
                tov = EXCLUDED.tov,
                pf = EXCLUDED.pf,
                pts = EXCLUDED.pts,
                source_snapshot_id = EXCLUDED.source_snapshot_id
            RETURNING {Columns};
            """;

        return SaveAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, entity.GameId),
            Parameter(NpgsqlDbType.Bigint, entity.TeamSeasonId),
            Parameter(NpgsqlDbType.Smallint, entity.ScopeNo),
            Parameter(NpgsqlDbType.Integer, entity.SecondsPlayed),
            Parameter(NpgsqlDbType.Integer, entity.Fgm),
            Parameter(NpgsqlDbType.Integer, entity.Fga),
            Parameter(NpgsqlDbType.Integer, entity.Fg3m),
            Parameter(NpgsqlDbType.Integer, entity.Fg3a),
            Parameter(NpgsqlDbType.Integer, entity.Ftm),
            Parameter(NpgsqlDbType.Integer, entity.Fta),
            Parameter(NpgsqlDbType.Integer, entity.Orb),
            Parameter(NpgsqlDbType.Integer, entity.Drb),
            Parameter(NpgsqlDbType.Integer, entity.Trb),
            Parameter(NpgsqlDbType.Integer, entity.Ast),
            Parameter(NpgsqlDbType.Integer, entity.Stl),
            Parameter(NpgsqlDbType.Integer, entity.Blk),
            Parameter(NpgsqlDbType.Integer, entity.Tov),
            Parameter(NpgsqlDbType.Integer, entity.Pf),
            Parameter(NpgsqlDbType.Integer, entity.Pts),
            Parameter(NpgsqlDbType.Bigint, entity.SourceSnapshotId));
    }

    private static TeamBoxScore Map(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        TeamSeasonId = reader.GetInt64(1),
        ScopeNo = reader.GetInt16(2),
        SecondsPlayed = ReadNullable<int>(reader, 3),
        Fgm = ReadNullable<int>(reader, 4),
        Fga = ReadNullable<int>(reader, 5),
        Fg3m = ReadNullable<int>(reader, 6),
        Fg3a = ReadNullable<int>(reader, 7),
        Ftm = ReadNullable<int>(reader, 8),
        Fta = ReadNullable<int>(reader, 9),
        Orb = ReadNullable<int>(reader, 10),
        Drb = ReadNullable<int>(reader, 11),
        Trb = ReadNullable<int>(reader, 12),
        Ast = ReadNullable<int>(reader, 13),
        Stl = ReadNullable<int>(reader, 14),
        Blk = ReadNullable<int>(reader, 15),
        Tov = ReadNullable<int>(reader, 16),
        Pf = ReadNullable<int>(reader, 17),
        Pts = ReadNullable<int>(reader, 18),
        SourceSnapshotId = reader.GetInt64(19)
    };
}

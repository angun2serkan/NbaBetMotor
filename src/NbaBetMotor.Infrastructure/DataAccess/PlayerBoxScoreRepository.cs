using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class PlayerBoxScoreRepository : PostgresRepository, IPlayerBoxScoreRepository
{
    private const string Columns = """
        game_id, player_id, team_season_id, scope_no, participated_in_scope, seconds_played, fgm,
        fga, fg3m, fg3a, ftm, fta, orb, drb, trb, ast, stl, blk, tov, pf, pts, plus_minus,
        game_score, source_snapshot_id
        """;

    public PlayerBoxScoreRepository(PostgresSession session) : base(session)
    {
    }

    public Task<PlayerBoxScore?> GetAsync(
        long gameId, long playerId, short scopeNo,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.player_box_scores
            WHERE game_id = $1 AND player_id = $2 AND scope_no = $3;
            """;

        return QuerySingleAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId),
            Parameter(NpgsqlDbType.Bigint, playerId),
            Parameter(NpgsqlDbType.Smallint, scopeNo));
    }

    public Task<IReadOnlyList<PlayerBoxScore>> GetByGameAsync(
        long gameId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.player_box_scores
            WHERE game_id = $1
            ORDER BY game_id, player_id, scope_no;
            """;

        return QueryAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId));
    }

    public Task<PlayerBoxScore> UpsertAsync(
        PlayerBoxScore entity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            INSERT INTO nba.player_box_scores ({Columns})
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20, $21, $22, $23, $24)
            ON CONFLICT (game_id, player_id, scope_no) DO UPDATE SET
                team_season_id = EXCLUDED.team_season_id,
                participated_in_scope = EXCLUDED.participated_in_scope,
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
                plus_minus = EXCLUDED.plus_minus,
                game_score = EXCLUDED.game_score,
                source_snapshot_id = EXCLUDED.source_snapshot_id
            RETURNING {Columns};
            """;

        return SaveAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, entity.GameId),
            Parameter(NpgsqlDbType.Bigint, entity.PlayerId),
            Parameter(NpgsqlDbType.Bigint, entity.TeamSeasonId),
            Parameter(NpgsqlDbType.Smallint, entity.ScopeNo),
            Parameter(NpgsqlDbType.Boolean, entity.ParticipatedInScope),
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
            Parameter(NpgsqlDbType.Integer, entity.PlusMinus),
            Parameter(NpgsqlDbType.Numeric, entity.GameScore),
            Parameter(NpgsqlDbType.Bigint, entity.SourceSnapshotId));
    }

    private static PlayerBoxScore Map(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        PlayerId = reader.GetInt64(1),
        TeamSeasonId = reader.GetInt64(2),
        ScopeNo = reader.GetInt16(3),
        ParticipatedInScope = ReadNullable<bool>(reader, 4),
        SecondsPlayed = ReadNullable<int>(reader, 5),
        Fgm = ReadNullable<int>(reader, 6),
        Fga = ReadNullable<int>(reader, 7),
        Fg3m = ReadNullable<int>(reader, 8),
        Fg3a = ReadNullable<int>(reader, 9),
        Ftm = ReadNullable<int>(reader, 10),
        Fta = ReadNullable<int>(reader, 11),
        Orb = ReadNullable<int>(reader, 12),
        Drb = ReadNullable<int>(reader, 13),
        Trb = ReadNullable<int>(reader, 14),
        Ast = ReadNullable<int>(reader, 15),
        Stl = ReadNullable<int>(reader, 16),
        Blk = ReadNullable<int>(reader, 17),
        Tov = ReadNullable<int>(reader, 18),
        Pf = ReadNullable<int>(reader, 19),
        Pts = ReadNullable<int>(reader, 20),
        PlusMinus = ReadNullable<int>(reader, 21),
        GameScore = ReadNullable<decimal>(reader, 22),
        SourceSnapshotId = reader.GetInt64(23)
    };
}

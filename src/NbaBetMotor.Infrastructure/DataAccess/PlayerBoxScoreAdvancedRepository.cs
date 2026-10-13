using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class PlayerBoxScoreAdvancedRepository : PostgresRepository, IPlayerBoxScoreAdvancedRepository
{
    private const string Columns = """
        game_id, player_id, scope_no, ts_ratio, efg_ratio, three_pa_rate, ft_rate, orb_ratio,
        drb_ratio, trb_ratio, ast_ratio, stl_ratio, blk_ratio, tov_ratio, usg_ratio,
        offensive_rating, defensive_rating, bpm, source_snapshot_id
        """;

    public PlayerBoxScoreAdvancedRepository(PostgresSession session) : base(session)
    {
    }

    public Task<PlayerBoxScoreAdvanced?> GetAsync(
        long gameId, long playerId, short scopeNo,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.player_box_score_advanced
            WHERE game_id = $1 AND player_id = $2 AND scope_no = $3;
            """;

        return QuerySingleAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId),
            Parameter(NpgsqlDbType.Bigint, playerId),
            Parameter(NpgsqlDbType.Smallint, scopeNo));
    }

    public Task<IReadOnlyList<PlayerBoxScoreAdvanced>> GetByGameAsync(
        long gameId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.player_box_score_advanced
            WHERE game_id = $1
            ORDER BY game_id, player_id, scope_no;
            """;

        return QueryAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId));
    }

    public Task<PlayerBoxScoreAdvanced> UpsertAsync(
        PlayerBoxScoreAdvanced entity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            INSERT INTO nba.player_box_score_advanced ({Columns})
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19)
            ON CONFLICT (game_id, player_id, scope_no) DO UPDATE SET
                ts_ratio = EXCLUDED.ts_ratio,
                efg_ratio = EXCLUDED.efg_ratio,
                three_pa_rate = EXCLUDED.three_pa_rate,
                ft_rate = EXCLUDED.ft_rate,
                orb_ratio = EXCLUDED.orb_ratio,
                drb_ratio = EXCLUDED.drb_ratio,
                trb_ratio = EXCLUDED.trb_ratio,
                ast_ratio = EXCLUDED.ast_ratio,
                stl_ratio = EXCLUDED.stl_ratio,
                blk_ratio = EXCLUDED.blk_ratio,
                tov_ratio = EXCLUDED.tov_ratio,
                usg_ratio = EXCLUDED.usg_ratio,
                offensive_rating = EXCLUDED.offensive_rating,
                defensive_rating = EXCLUDED.defensive_rating,
                bpm = EXCLUDED.bpm,
                source_snapshot_id = EXCLUDED.source_snapshot_id
            RETURNING {Columns};
            """;

        return SaveAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, entity.GameId),
            Parameter(NpgsqlDbType.Bigint, entity.PlayerId),
            Parameter(NpgsqlDbType.Smallint, entity.ScopeNo),
            Parameter(NpgsqlDbType.Numeric, entity.TsRatio),
            Parameter(NpgsqlDbType.Numeric, entity.EfgRatio),
            Parameter(NpgsqlDbType.Numeric, entity.ThreePaRate),
            Parameter(NpgsqlDbType.Numeric, entity.FtRate),
            Parameter(NpgsqlDbType.Numeric, entity.OrbRatio),
            Parameter(NpgsqlDbType.Numeric, entity.DrbRatio),
            Parameter(NpgsqlDbType.Numeric, entity.TrbRatio),
            Parameter(NpgsqlDbType.Numeric, entity.AstRatio),
            Parameter(NpgsqlDbType.Numeric, entity.StlRatio),
            Parameter(NpgsqlDbType.Numeric, entity.BlkRatio),
            Parameter(NpgsqlDbType.Numeric, entity.TovRatio),
            Parameter(NpgsqlDbType.Numeric, entity.UsgRatio),
            Parameter(NpgsqlDbType.Numeric, entity.OffensiveRating),
            Parameter(NpgsqlDbType.Numeric, entity.DefensiveRating),
            Parameter(NpgsqlDbType.Numeric, entity.Bpm),
            Parameter(NpgsqlDbType.Bigint, entity.SourceSnapshotId));
    }

    private static PlayerBoxScoreAdvanced Map(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        PlayerId = reader.GetInt64(1),
        ScopeNo = reader.GetInt16(2),
        TsRatio = ReadNullable<decimal>(reader, 3),
        EfgRatio = ReadNullable<decimal>(reader, 4),
        ThreePaRate = ReadNullable<decimal>(reader, 5),
        FtRate = ReadNullable<decimal>(reader, 6),
        OrbRatio = ReadNullable<decimal>(reader, 7),
        DrbRatio = ReadNullable<decimal>(reader, 8),
        TrbRatio = ReadNullable<decimal>(reader, 9),
        AstRatio = ReadNullable<decimal>(reader, 10),
        StlRatio = ReadNullable<decimal>(reader, 11),
        BlkRatio = ReadNullable<decimal>(reader, 12),
        TovRatio = ReadNullable<decimal>(reader, 13),
        UsgRatio = ReadNullable<decimal>(reader, 14),
        OffensiveRating = ReadNullable<decimal>(reader, 15),
        DefensiveRating = ReadNullable<decimal>(reader, 16),
        Bpm = ReadNullable<decimal>(reader, 17),
        SourceSnapshotId = reader.GetInt64(18)
    };
}

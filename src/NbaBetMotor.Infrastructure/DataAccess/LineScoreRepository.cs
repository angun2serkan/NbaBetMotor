using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class LineScoreRepository : PostgresRepository, ILineScoreRepository
{
    private const string Columns = """
        game_id, team_season_id, scope_no, pts, source_snapshot_id
        """;

    public LineScoreRepository(PostgresSession session) : base(session)
    {
    }

    public Task<LineScore?> GetAsync(
        long gameId, long teamSeasonId, short scopeNo,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.line_scores
            WHERE game_id = $1 AND team_season_id = $2 AND scope_no = $3;
            """;

        return QuerySingleAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId),
            Parameter(NpgsqlDbType.Bigint, teamSeasonId),
            Parameter(NpgsqlDbType.Smallint, scopeNo));
    }

    public Task<IReadOnlyList<LineScore>> GetByGameAsync(
        long gameId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            SELECT {Columns}
            FROM nba.line_scores
            WHERE game_id = $1
            ORDER BY game_id, team_season_id, scope_no;
            """;

        return QueryAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId));
    }

    public Task<LineScore> UpsertAsync(
        LineScore entity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            INSERT INTO nba.line_scores ({Columns})
            VALUES ($1, $2, $3, $4, $5)
            ON CONFLICT (game_id, team_season_id, scope_no) DO UPDATE SET
                pts = EXCLUDED.pts,
                source_snapshot_id = EXCLUDED.source_snapshot_id
            RETURNING {Columns};
            """;

        return SaveAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, entity.GameId),
            Parameter(NpgsqlDbType.Bigint, entity.TeamSeasonId),
            Parameter(NpgsqlDbType.Smallint, entity.ScopeNo),
            Parameter(NpgsqlDbType.Integer, entity.Pts),
            Parameter(NpgsqlDbType.Bigint, entity.SourceSnapshotId));
    }

    private static LineScore Map(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        TeamSeasonId = reader.GetInt64(1),
        ScopeNo = reader.GetInt16(2),
        Pts = reader.GetInt32(3),
        SourceSnapshotId = reader.GetInt64(4)
    };
}

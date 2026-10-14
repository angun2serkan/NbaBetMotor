using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class GameScopeRepository : PostgresRepository, IGameScopeRepository
{
    private const string Columns = "game_id, scope_no, label, duration_seconds";

    public GameScopeRepository(PostgresSession session) : base(session)
    {
    }

    public Task<GameScope?> GetAsync(long gameId, short scopeNo, CancellationToken cancellationToken = default) =>
        Db.GameScopes.SingleOrDefaultAsync(x => x.GameId == gameId && x.ScopeNo == scopeNo, cancellationToken);

    public Task<IReadOnlyList<GameScope>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default) =>
        ReadAsync(Db.GameScopes.Where(x => x.GameId == gameId).OrderBy(x => x.ScopeNo), cancellationToken);

    public Task<GameScope> UpsertAsync(GameScope gameScope, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gameScope);
        return SaveAsync($"""
            INSERT INTO nba.game_scopes AS existing (game_id, scope_no, duration_seconds)
            VALUES ($1, $2, $3)
            ON CONFLICT (game_id, scope_no) DO UPDATE SET
                duration_seconds = COALESCE(EXCLUDED.duration_seconds, existing.duration_seconds)
            RETURNING {Columns};
            """, MapGameScope, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameScope.GameId),
            Parameter(NpgsqlDbType.Smallint, gameScope.ScopeNo),
            Parameter(NpgsqlDbType.Integer, gameScope.DurationSeconds));
    }

    private static GameScope MapGameScope(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        // Label is read-only in the model and follows the same expression as PostgreSQL.
        ScopeNo = reader.GetInt16(1),
        DurationSeconds = ReadNullable<int>(reader, 3)
    };
}

using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

/// <summary>Accesses nba.player_box_score_advanced; primary key: (GameId, PlayerId, ScopeNo).</summary>
public interface IPlayerBoxScoreAdvancedRepository
{
    /// <summary>Returns the row matching all primary key values, or null when absent.</summary>
    Task<PlayerBoxScoreAdvanced?> GetAsync(long gameId, long playerId, short scopeNo, CancellationToken cancellationToken = default);

    /// <summary>Lists the game's rows in deterministic primary key order.</summary>
    Task<IReadOnlyList<PlayerBoxScoreAdvanced>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or replaces the row identified by its composite primary key and returns persisted values.
    /// Null metrics replace earlier values; they mean unknown and are never converted to zero.
    /// Full-game totals and individual periods remain separate rows.
    /// </summary>
    Task<PlayerBoxScoreAdvanced> UpsertAsync(PlayerBoxScoreAdvanced entity, CancellationToken cancellationToken = default);
}

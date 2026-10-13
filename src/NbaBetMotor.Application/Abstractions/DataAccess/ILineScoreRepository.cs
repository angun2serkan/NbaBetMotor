using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

/// <summary>Accesses nba.line_scores; primary key: (GameId, TeamSeasonId, ScopeNo).</summary>
public interface ILineScoreRepository
{
    /// <summary>Returns the row matching all primary key values, or null when absent.</summary>
    Task<LineScore?> GetAsync(long gameId, long teamSeasonId, short scopeNo, CancellationToken cancellationToken = default);

    /// <summary>Lists the game's rows in deterministic primary key order.</summary>
    Task<IReadOnlyList<LineScore>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or replaces the score for one team and period, including its source snapshot.
    /// Full-game totals are excluded; ScopeNo must identify a quarter or overtime.
    /// </summary>
    Task<LineScore> UpsertAsync(LineScore entity, CancellationToken cancellationToken = default);
}

using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

/// <summary>Accesses nba.team_box_score_advanced; primary key: (GameId, TeamSeasonId, ScopeNo).</summary>
public interface ITeamBoxScoreAdvancedRepository
{
    /// <summary>Returns the row matching all primary key values, or null when absent.</summary>
    Task<TeamBoxScoreAdvanced?> GetAsync(long gameId, long teamSeasonId, short scopeNo, CancellationToken cancellationToken = default);

    /// <summary>Lists the game's rows in deterministic primary key order.</summary>
    Task<IReadOnlyList<TeamBoxScoreAdvanced>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or replaces the row identified by its composite primary key and returns persisted values.
    /// Null metrics replace earlier values; they mean unknown and are never converted to zero.
    /// Full-game totals and individual periods remain separate rows.
    /// </summary>
    Task<TeamBoxScoreAdvanced> UpsertAsync(TeamBoxScoreAdvanced entity, CancellationToken cancellationToken = default);
}

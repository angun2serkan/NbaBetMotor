using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

/// <summary>Accesses nba.box_score_coverage; primary key: (GameId, TeamSeasonId, ScopeNo, Dataset).</summary>
public interface IBoxScoreCoverageRepository
{
    /// <summary>Returns the row matching all primary key values, or null when absent.</summary>
    Task<BoxScoreCoverage?> GetAsync(long gameId, long teamSeasonId, short scopeNo, string dataset, CancellationToken cancellationToken = default);

    /// <summary>Lists the game's rows in deterministic primary key order.</summary>
    Task<IReadOnlyList<BoxScoreCoverage>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or replaces the latest check for one game, team, scope and dataset.
    /// State, snapshot, checked timestamp and error are replaced, including supplied null values.
    /// </summary>
    Task<BoxScoreCoverage> UpsertAsync(BoxScoreCoverage entity, CancellationToken cancellationToken = default);
}

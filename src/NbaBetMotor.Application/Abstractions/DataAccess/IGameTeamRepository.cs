using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IGameTeamRepository
{
    Task<GameTeam?> GetAsync(long gameId, long teamSeasonId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GameTeam>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default);

    /// <summary>Inserts or updates by game and team; null scores and snapshot IDs preserve known values.</summary>
    Task<GameTeam> UpsertAsync(GameTeam gameTeam, CancellationToken cancellationToken = default);
}

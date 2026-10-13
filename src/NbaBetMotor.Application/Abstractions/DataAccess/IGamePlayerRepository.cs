using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IGamePlayerRepository
{
    Task<GamePlayer?> GetAsync(long gameId, long playerId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GamePlayer>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts or updates by game and player; team assignment changes only this match.
    /// Null raw status and starter status preserve known values.
    /// </summary>
    Task<GamePlayer> UpsertAsync(GamePlayer gamePlayer, CancellationToken cancellationToken = default);
}

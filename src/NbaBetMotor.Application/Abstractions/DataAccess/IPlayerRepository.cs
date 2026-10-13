using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IPlayerRepository
{
    Task<IReadOnlyList<Player>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<Player?> GetByIdAsync(long playerId, CancellationToken cancellationToken = default);

    Task<Player?> GetByBrefIdAsync(string brefPlayerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Saves by BrefPlayerId, retaining the database identity.
    /// Null optional metadata preserves previously known values.
    /// </summary>
    Task<Player> UpsertAsync(Player player, CancellationToken cancellationToken = default);
}

using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IGameScopeRepository
{
    Task<GameScope?> GetAsync(long gameId, short scopeNo, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GameScope>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default);

    /// <summary>Inserts or updates a scope; label is generated, and a null duration preserves a known duration.</summary>
    Task<GameScope> UpsertAsync(GameScope gameScope, CancellationToken cancellationToken = default);
}

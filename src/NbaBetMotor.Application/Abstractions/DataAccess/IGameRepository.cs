using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IGameRepository
{
    Task<Game?> GetByIdAsync(long gameId, CancellationToken cancellationToken = default);
    Task<Game?> GetByBrefIdAsync(string brefGameId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Game>> GetBySeasonAsync(
        long seasonId, bool regularSeasonOnly = true, CancellationToken cancellationToken = default);

    /// <summary>
    /// Inserts a game, or updates the same source game when BrefGameId already exists.
    /// Games without a source ID receive a new internal ID; retain it and use UpdateAsync
    /// when a source link becomes available or the scheduled date changes.
    /// Database-generated identity and creation timestamps are preserved.
    /// </summary>
    Task<Game> AddAsync(Game game, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates by GameId and returns stored values; throws KeyNotFoundException when absent.
    /// Null source/schedule metadata preserves known values. CreatedAt is never overwritten.
    /// </summary>
    Task<Game> UpdateAsync(Game game, CancellationToken cancellationToken = default);
}

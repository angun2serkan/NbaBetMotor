using NbaBetMotor.Application.Games.Models;

namespace NbaBetMotor.Application.Abstractions.Games;

public interface IGameQueryService
{
    Task<IReadOnlyList<GameListResponse>> GetBySeasonAsync(int seasonEndYear,
        DateOnly? fromDate = null, DateOnly? toDate = null, CancellationToken cancellationToken = default);

    Task<GameDetailQueryResult> GetByIdAsync(long gameId, short scopeNo = 0,
        CancellationToken cancellationToken = default);
}

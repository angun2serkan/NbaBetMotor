using NbaBetMotor.Application.Games.Models;

namespace NbaBetMotor.Application.Abstractions.Games;

public interface IBoxScoreListQueryService
{
    Task<BoxScoreListPage> ListAsync(BoxScoreListFilter filter, CancellationToken cancellationToken = default);
}

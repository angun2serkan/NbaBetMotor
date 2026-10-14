using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IBoxScoreWarningRepository
{
    Task<IReadOnlyList<BoxScoreWarning>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default);
    /// <summary>Replace warnings only for a dataset whose incoming facts are available, inside the import transaction.</summary>
    Task ReplaceAsync(long gameId, long teamSeasonId, short scopeNo, string dataset,
        IReadOnlyList<BoxScoreWarning> warnings, CancellationToken cancellationToken = default);
}

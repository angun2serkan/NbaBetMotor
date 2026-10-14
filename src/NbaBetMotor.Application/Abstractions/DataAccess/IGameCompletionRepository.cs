using NbaBetMotor.Application.Scraping;
namespace NbaBetMotor.Application.Abstractions.DataAccess;
public interface IGameCompletionRepository
{
    Task<IReadOnlyList<CompletedGame>> GetBySeasonAsync(long seasonId, CancellationToken cancellationToken = default);
}

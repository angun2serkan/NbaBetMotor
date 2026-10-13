using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.Scraping;

public interface IScheduleGameService
{
    /// <summary>
    /// Saves an eligible schedule row and returns its stable internal identity.
    /// Nonregular or out-of-range rows return null. A final result is promoted by the full import service.
    /// </summary>
    Task<Game?> SaveAsync(ScrapeRunContext context, Game game, CancellationToken cancellationToken = default);
}

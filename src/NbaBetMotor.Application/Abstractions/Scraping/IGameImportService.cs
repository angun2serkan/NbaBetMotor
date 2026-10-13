using NbaBetMotor.Application.Scraping;

namespace NbaBetMotor.Application.Abstractions.Scraping;

public interface IGameImportService
{
    Task<GameImportResult> ImportAsync(
        ScrapeRunContext context, GameImportBatch batch, CancellationToken cancellationToken = default);
}

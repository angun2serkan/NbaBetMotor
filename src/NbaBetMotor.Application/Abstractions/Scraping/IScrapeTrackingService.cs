using NbaBetMotor.Application.Scraping;
namespace NbaBetMotor.Application.Abstractions.Scraping;
public interface IScrapeTrackingService
{
    Task<ScrapeGamePage?> GetGamesAsync(long runId, string group, int page, int pageSize, CancellationToken cancellationToken = default);
    Task<ScrapeRequest> CreateRetryAsync(long runId, string? gameKey, CancellationToken cancellationToken = default);
    Task BackfillHistoryAsync(CancellationToken cancellationToken = default);
}

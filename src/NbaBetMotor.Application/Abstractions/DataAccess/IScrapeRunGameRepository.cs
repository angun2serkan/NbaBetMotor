using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
namespace NbaBetMotor.Application.Abstractions.DataAccess;
public interface IScrapeRunGameRepository
{
    Task MarkReviewedAsync(long gameId, CancellationToken cancellationToken = default);
    Task RegisterAsync(IReadOnlyList<ScrapeRunGame> games, CancellationToken cancellationToken = default);
    Task SetStateAsync(long runId, string gameKey, string status, long? gameId = null,
        long? snapshotId = null, string? error = null, CancellationToken cancellationToken = default);
    Task FinishPendingAsync(long runId, string reason, CancellationToken cancellationToken = default);
    Task<ScrapeGameSummary> GetSummaryAsync(long runId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScrapeRunGame>> GetByRunAsync(long runId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScrapeRunGame>> GetPageAsync(long runId, bool saved, int page, int pageSize,
        CancellationToken cancellationToken = default);
}

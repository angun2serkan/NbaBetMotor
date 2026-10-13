using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.Scraping;

public interface IScrapeRunService
{
    Task<ScrapeRunContext> StartAsync(ScrapeRequest request, CancellationToken cancellationToken = default);
    Task<ScrapeRun> CompleteAsync(
        ScrapeRunContext context, ScrapeRunOutcome outcome, CancellationToken cancellationToken = default);
    /// <summary>Runs fetch/parse/import work and records success, partial failure, failure or cancellation.</summary>
    Task<ScrapeRunCompletion> ExecuteAsync(
        ScrapeRequest request,
        Func<ScrapeRunContext, CancellationToken, Task<ScrapeRunOutcome>> operation,
        CancellationToken cancellationToken = default);
}

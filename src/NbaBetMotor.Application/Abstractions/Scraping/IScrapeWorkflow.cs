using NbaBetMotor.Application.Scraping;
namespace NbaBetMotor.Application.Abstractions.Scraping;
public interface IScrapeWorkflow
{
    Task<ScrapeRunOutcome> ExecuteAsync(ScrapeRunContext context,
        Action<ScrapeProgress>? reportProgress = null, CancellationToken cancellationToken = default);
}

namespace NbaBetMotor.Application.Scraping.Nba;

public interface INbaScrapeWorkflow
{
    Task<ScrapeRunOutcome> ExecuteAsync(ScrapeRunContext context,
        Action<ScrapeProgress>? reportProgress = null, CancellationToken cancellationToken = default);
}

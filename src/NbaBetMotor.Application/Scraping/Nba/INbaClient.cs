namespace NbaBetMotor.Application.Scraping.Nba;

public interface INbaClient
{
    Task<FetchedDocument> FetchAsync(Uri url, CancellationToken cancellationToken = default);
}

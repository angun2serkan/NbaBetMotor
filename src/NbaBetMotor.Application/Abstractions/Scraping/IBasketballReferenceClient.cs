using NbaBetMotor.Application.Scraping;

namespace NbaBetMotor.Application.Abstractions.Scraping;

public interface IBasketballReferenceClient
{
    Task<FetchedDocument> FetchAsync(Uri url, CancellationToken cancellationToken = default);
}

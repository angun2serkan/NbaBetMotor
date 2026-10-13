using NbaBetMotor.Application.Scraping;

namespace NbaBetMotor.Application.Abstractions.Scraping;

public interface IRawHtmlStore
{
    Task<StoredHtml> SaveAsync(byte[] body, CancellationToken cancellationToken = default);
}

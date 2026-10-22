using NbaBetMotor.Application.Scraping;

namespace NbaBetMotor.Application.Abstractions.Scraping;

public interface ISourceDocumentService
{
    Task<CapturedDocument> FetchAsync(
        SourceCaptureContext context, Uri url, CancellationToken cancellationToken = default);
    Task<CapturedDocument> FetchAsync(
        ScrapeRunContext context, Uri url, CancellationToken cancellationToken = default);
}

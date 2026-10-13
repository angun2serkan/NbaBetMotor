using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Scraping;

public sealed class SourceDocumentService : ISourceDocumentService
{
    private readonly IBasketballReferenceClient _client;
    private readonly IRawHtmlStore _store;
    private readonly IScrapeRunRepository _runs;
    private readonly ISourceSnapshotRepository _snapshots;

    public SourceDocumentService(IBasketballReferenceClient client, IRawHtmlStore store,
        IScrapeRunRepository runs, ISourceSnapshotRepository snapshots)
    {
        _client = client;
        _store = store;
        _runs = runs;
        _snapshots = snapshots;
    }

    public async Task<CapturedDocument> FetchAsync(ScrapeRunContext context, Uri url,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        GameImportValidator.ValidateContext(context);
        var run = await _runs.GetByIdAsync(context.RunId, cancellationToken)
            ?? throw new KeyNotFoundException("Scrape run was not found.");
        if (run.Status != ScrapeRunStatuses.Running || run.ParserVersion != context.ParserVersion)
            throw new InvalidOperationException("Source documents require an active matching scrape run.");
        var fetched = await _client.FetchAsync(url, cancellationToken);
        var stored = fetched.Body.Length == 0 ? null : await _store.SaveAsync(fetched.Body, cancellationToken);
        var snapshot = await _snapshots.AddAsync(new SourceSnapshot
        {
            RunId = context.RunId, Url = fetched.Url.AbsoluteUri,
            HttpStatus = fetched.HttpStatus is { } status ? checked((short)status) : null,
            BodySha256 = stored?.Sha256, RawHtmlPath = stored?.Path,
            ParserVersion = context.ParserVersion,
            ErrorText = fetched.ErrorText ?? (fetched.HttpStatus == 200 && fetched.Body.Length == 0
                ? "The response contained no HTML." : null)
        }, cancellationToken);
        return new CapturedDocument(snapshot, fetched.Body);
    }
}

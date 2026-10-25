using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Application.Scraping.Nba;

namespace NbaBetMotor.Application.Scraping;

public sealed class SourceDocumentService : ISourceDocumentService
{
    private readonly IBasketballReferenceClient _client;
    private readonly IRawHtmlStore _store;
    private readonly IScrapeRunRepository _runs;
    private readonly ISourceSnapshotRepository _snapshots;
    private readonly INbaClient? _nbaClient;

    public SourceDocumentService(IBasketballReferenceClient client, IRawHtmlStore store,
        IScrapeRunRepository runs, ISourceSnapshotRepository snapshots, INbaClient? nbaClient = null)
    {
        _client = client;
        _store = store;
        _runs = runs;
        _snapshots = snapshots;
        _nbaClient = nbaClient;
    }

    public async Task<CapturedDocument> FetchAsync(ScrapeRunContext context, Uri url,
        CancellationToken cancellationToken = default)
    {
        GameImportValidator.ValidateContext(context);
        return await FetchAsync(new SourceCaptureContext(context.RunId, context.ParserVersion, "box_scores", context.Provider), url, cancellationToken);
    }

    public async Task<CapturedDocument> FetchAsync(SourceCaptureContext context, Uri url,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.RunId <= 0 || string.IsNullOrWhiteSpace(context.ParserVersion) || context.JobType is not ("box_scores" or "depth_charts") ||
            !SourceProviders.IsKnown(context.Provider) || (context.JobType == ScrapeJobTypes.DepthCharts && context.Provider != SourceProviders.BasketballReference))
            throw new ArgumentException("An active source capture context is required.", nameof(context));
        cancellationToken.ThrowIfCancellationRequested();
        var run = await _runs.GetByIdAsync(context.RunId, cancellationToken)
            ?? throw new KeyNotFoundException("Scrape run was not found.");
        if (run.Status != ScrapeRunStatuses.Running || run.ParserVersion != context.ParserVersion || run.JobType != context.JobType || run.Provider != context.Provider)
            throw new InvalidOperationException("Source documents require an active matching scrape run.");
        var fetched = context.Provider == SourceProviders.Nba
            ? await (_nbaClient ?? throw new InvalidOperationException("NBA source transport is not configured.")).FetchAsync(url, cancellationToken)
            : await _client.FetchAsync(url, cancellationToken);
        var stored = fetched.Body.Length == 0 ? null : await _store.SaveAsync(fetched.Body, cancellationToken);
        var snapshot = await _snapshots.AddAsync(new SourceSnapshot
        {
            RunId = context.RunId, Url = fetched.Url.AbsoluteUri,
            Provider = context.Provider, ContentType = fetched.ContentType ?? "text/html",
            HttpStatus = fetched.HttpStatus is { } status ? checked((short)status) : null,
            BodySha256 = stored?.Sha256, RawHtmlPath = stored?.Path,
            ParserVersion = context.ParserVersion,
            ErrorText = fetched.ErrorText ?? (fetched.HttpStatus == 200 && fetched.Body.Length == 0
                ? "The response contained no source document." : null)
        }, cancellationToken);
        return new CapturedDocument(snapshot, fetched.Body);
    }
}

using System.Reflection;
using System.Text;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.Scraping.Nba;

static class NbaScrapeWorkflowVerification
{
    private const string Url = "https://www.nba.com/game/cle-vs-phi-0022600006/box-score";
    private static int _checks;

    public static async Task RunAsync()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("NbaSourceFixtures.cle-phi-0022600006.next-data.json")
            ?? throw new InvalidOperationException("NBA workflow source fixture is missing.");
        using var reader = new StreamReader(stream);
        var body = Encoding.UTF8.GetBytes(await reader.ReadToEndAsync());
        foreach (var status in new[] { "published", "matched", "pending_identity", "conflict" })
        {
            var source = new Documents(body);
            var imports = new Imports(status);
            var tracking = new Tracking();
            var progress = new List<ScrapeProgress>();
            var outcome = await new NbaScrapeWorkflow(source, new NbaPageParser(), imports, tracking).ExecuteAsync(Context(), progress.Add);
            Assert(source.Context is { Provider: SourceProviders.Nba, JobType: ScrapeJobTypes.BoxScores, RunId: 91 } && source.Calls == 1,
                "A manual NBA job captures exactly one source with matching provider provenance");
            Assert(imports.Calls == 1 && imports.SnapshotId == 700 && imports.RunId == 91, "NBA evidence capture receives the actual source snapshot and run");
            var row = tracking.Rows.Single();
            Assert(row is { GameKey: "0022600006", BrefGameId: null, AwayBrefCode: "", HomeBrefCode: "", GameDate: var date }
                && date == new DateOnly(2026, 10, 22) && row.AwayTeam == "Cleveland Cavaliers" && row.HomeTeam == "Philadelphia 76ers",
                "Tracking uses verified source identities, names and dates without fabricated BRef values");
            Assert(row.Status == (status == "published" ? ScrapeGameStatuses.Succeeded : status == "matched" ? ScrapeGameStatuses.AlreadySaved : ScrapeGameStatuses.NeedsReview),
                "Identity and conflict states remain reviewable while published or matched evidence succeeds");
            Assert(outcome.FailedGames == 0 && outcome.ImportedGames == (status == "published" ? 1 : 0)
                && outcome.SkippedGames == (status == "published" ? 0 : 1), "A matched or pending source is not counted as a new canonical import");
            Assert(progress.Last().CurrentGameId == "0022600006" && progress.Last().Stage == "completed", "NBA progress preserves its source game ID");
        }
        {
            var source = new Documents(body) { Status = 403, Error = "NBA returned HTTP 403." };
            var imports = new Imports("published");
            var tracking = new Tracking();
            var outcome = await new NbaScrapeWorkflow(source, new NbaPageParser(), imports, tracking).ExecuteAsync(Context());
            Assert(outcome.FailedGames == 1 && outcome.ErrorText!.Contains("HTTP 403", StringComparison.Ordinal) && imports.Calls == 0
                && tracking.Rows.Count == 0 && source.Calls == 1, "Blocked source requests fail clearly without inventing a game date, tracking row or import");
        }
        {
            var source = new Documents([]) { Status = null, Error = "NBA access is paused after HTTP 403; explicit reset is required." };
            var outcome = await new NbaScrapeWorkflow(source, new NbaPageParser(), new Imports("published"), new Tracking()).ExecuteAsync(Context());
            Assert(outcome.FailedGames == 1 && outcome.ErrorText!.Contains("yeni HTTP isteği gönderilmedi", StringComparison.Ordinal)
                && !outcome.ErrorText.Contains("Ham yanıt saklandı", StringComparison.Ordinal), "A paused provider with no HTTP response does not claim that new raw bytes were retained");
        }
        {
            var tracking = new Tracking();
            var imports = new Imports("published");
            var outcome = await new NbaScrapeWorkflow(new Documents(Encoding.UTF8.GetBytes("<h1>Access denied</h1>")), new NbaPageParser(), imports, tracking)
                .ExecuteAsync(Context());
            Assert(outcome.FailedGames == 1 && tracking.Rows.Count == 0 && imports.Calls == 0, "An invalid HTTP200 source cannot create dimensions or evidence imports");
        }
        {
            var tracking = new Tracking();
            var imports = new Imports("published");
            var context = Context() with { FromDate = new DateOnly(2026, 10, 23) };
            var outcome = await new NbaScrapeWorkflow(new Documents(body), new NbaPageParser(), imports, tracking).ExecuteAsync(context);
            Assert(outcome is { ImportedGames: 0, SkippedGames: 1, FailedGames: 0 } && imports.Calls == 0
                && tracking.Rows.Single().Status == ScrapeGameStatuses.NotReady, "An out-of-range NBA date is recorded truthfully but cannot enter an import");
        }
        {
            var tracking = new Tracking();
            var imports = new Imports("published") { Fail = true };
            var outcome = await new NbaScrapeWorkflow(new Documents(body), new NbaPageParser(), imports, tracking).ExecuteAsync(Context());
            Assert(outcome.FailedGames == 1 && tracking.Rows.Single() is { Status: ScrapeGameStatuses.Failed, SourceSnapshotId: 700 },
                "An import failure retains the verified tracking row and original source snapshot");
        }
        {
            var source = new Documents(body);
            var workflow = new NbaScrapeWorkflow(source, new NbaPageParser(), new Imports("published"), new Tracking());
            foreach (var context in new[] { Context() with { Mode = ScrapeRunModes.Historical }, Context() with { Provider = SourceProviders.BasketballReference },
                Context() with { TargetGameKeys = ["0022600007"] } })
            {
                try { await workflow.ExecuteAsync(context); throw new InvalidOperationException("An unsupported NBA job was accepted."); }
                catch (ArgumentException) { Assert(source.Calls == 0, "Unsupported provider, mode or retry identity sends no source request"); }
            }
            using var cancel = new CancellationTokenSource();
            cancel.Cancel();
            try { await workflow.ExecuteAsync(Context(), cancellationToken: cancel.Token); throw new InvalidOperationException("NBA cancellation was ignored."); }
            catch (OperationCanceledException) { Assert(source.Calls == 0, "NBA cancellation propagates without a source request"); }
        }
        Console.WriteLine($"NBA scrape workflow verification passed: {_checks} assertions, observed source fixture and fake persistence only.");
    }

    private static ScrapeRunContext Context() => new(91, 7, 2027, ScrapeRunModes.Manual, NbaPageParser.ParserVersion,
        null, null, Provider: SourceProviders.Nba, SourceGameUrl: Url);
    private static void Assert(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); _checks++; }

    private sealed class Documents(byte[] body) : ISourceDocumentService
    {
        public int Calls;
        public int? Status = 200;
        public string? Error;
        public SourceCaptureContext? Context;
        public Task<CapturedDocument> FetchAsync(ScrapeRunContext context, Uri url, CancellationToken cancellationToken = default) =>
            FetchAsync(new SourceCaptureContext(context.RunId, context.ParserVersion, ScrapeJobTypes.BoxScores, context.Provider), url, cancellationToken);
        public Task<CapturedDocument> FetchAsync(SourceCaptureContext context, Uri url, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++; Context = context;
            return Task.FromResult(new CapturedDocument(new SourceSnapshot
            {
                SnapshotId = 700, RunId = context.RunId, Url = url.AbsoluteUri, Provider = context.Provider,
                ParserVersion = context.ParserVersion, HttpStatus = Status is { } status ? (short)status : null, ErrorText = Error,
                RawHtmlPath = "/fake/retained-source.html", BodySha256 = new string('a', 64), ContentType = "text/html"
            }, body));
        }
    }
    private sealed class Imports(string status) : INbaSourceImportService
    {
        public int Calls;
        public long SnapshotId;
        public long RunId;
        public bool Fail;
        public Task<SourceImportSummary> CaptureAsync(ParsedNbaGame source, long snapshotId, long runId, CancellationToken cancellationToken = default)
        {
            Calls++; SnapshotId = snapshotId; RunId = runId;
            if (Fail) throw new InvalidDataException("Source import fixture failure.");
            return Task.FromResult(new SourceImportSummary(1, SourceProviders.Nba, source.SourceGameId, status == "pending_identity" ? null : 5,
                source.SeasonEndYear, source.GameDate, "CLE", "PHI", 106, 114, status, 1, Url, DateTimeOffset.UtcNow));
        }
        public Task<SourceImportPage> ListAsync(SourceImportFilter filter, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SourceImportDetail?> GetAsync(long importId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<SourceImportDetail> ResolveAsync(long importId, ResolveSourceImportRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<SourceImportSummary>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
    private sealed class Tracking : IScrapeRunGameRepository
    {
        public List<ScrapeRunGame> Rows { get; } = [];
        public Task RegisterAsync(IReadOnlyList<ScrapeRunGame> games, CancellationToken cancellationToken = default)
        { Rows.AddRange(games); return Task.CompletedTask; }
        public Task SetStateAsync(long runId, string gameKey, string status, long? gameId = null, long? snapshotId = null, string? error = null, CancellationToken cancellationToken = default)
        {
            var row = Rows.Single(value => value.RunId == runId && value.GameKey == gameKey);
            row.Status = status; row.GameId = gameId ?? row.GameId; row.SourceSnapshotId = snapshotId ?? row.SourceSnapshotId; row.ErrorText = error;
            return Task.CompletedTask;
        }
        public Task MarkReviewedAsync(long gameId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task FinishPendingAsync(long runId, string reason, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<ScrapeGameSummary> GetSummaryAsync(long runId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ScrapeRunGame>> GetByRunAsync(long runId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<ScrapeRunGame>>(Rows);
        public Task<IReadOnlyList<ScrapeRunGame>> GetPageAsync(long runId, bool saved, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}

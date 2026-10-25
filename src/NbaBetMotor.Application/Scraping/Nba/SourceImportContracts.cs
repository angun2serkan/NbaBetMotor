namespace NbaBetMotor.Application.Scraping.Nba;

public sealed record SourceImportFilter(string? Status = null, int Page = 1, int PageSize = 25);
public sealed record SourceImportSummary(long ImportId, string Provider, string SourceGameId,
    long? GameId, short SeasonEndYear, DateOnly GameDate, string AwayTeam, string HomeTeam,
    int AwayScore, int HomeScore, string Status, int Version, string SourceUrl,
    DateTimeOffset FetchedAt, string? Note = null);
public sealed record SourceImportPage(IReadOnlyList<SourceImportSummary> Items, int Total, int Page, int PageSize);
public sealed record SourceIdentityChoice(long Id, string Name, string? Code = null);
public sealed record SourcePlayerResolution(string SourcePlayerId, string Name, long? PlayerId,
    IReadOnlyList<SourceIdentityChoice> Candidates);
public sealed record SourceTeamResolution(string SourceTeamId, string Name, long? TeamSeasonId,
    IReadOnlyList<SourceIdentityChoice> Candidates);
public sealed record SourceDifference(string Dataset, short ScopeNo, long TeamSeasonId,
    long? PlayerId, string Field, string? ExistingValue, string? IncomingValue);
public sealed record SourceImportDetail(SourceImportSummary Summary, ParsedNbaGame Source,
    IReadOnlyList<SourcePlayerResolution> Players, IReadOnlyList<SourceTeamResolution> Teams,
    IReadOnlyList<SourceIdentityChoice> Franchises, IReadOnlyList<SourceDifference> Differences,
    bool HasApprovedReview);
public sealed record SourcePlayerMapping(string SourcePlayerId, long? PlayerId, bool CreateNew = false,
    string? BrefPlayerId = null);
public sealed record SourceTeamMapping(string SourceTeamId, long? TeamSeasonId, long? FranchiseId = null);
public sealed record ResolveSourceImportRequest(int Version, IReadOnlyList<SourcePlayerMapping> Players,
    IReadOnlyList<SourceTeamMapping> Teams, string Reason, bool PublishConflicts = false);

public interface INbaSourceImportService
{
    Task<SourceImportSummary> CaptureAsync(ParsedNbaGame source, long snapshotId, long runId,
        CancellationToken cancellationToken = default);
    Task<SourceImportPage> ListAsync(SourceImportFilter filter, CancellationToken cancellationToken = default);
    Task<SourceImportDetail?> GetAsync(long importId, CancellationToken cancellationToken = default);
    Task<SourceImportDetail> ResolveAsync(long importId, ResolveSourceImportRequest request,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SourceImportSummary>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default);
}

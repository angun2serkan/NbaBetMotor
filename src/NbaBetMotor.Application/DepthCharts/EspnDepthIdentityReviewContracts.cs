namespace NbaBetMotor.Application.DepthCharts;

public sealed record EspnDepthIdentityReview(long TeamSeasonId, string TeamName, long SourceSnapshotId, EspnIdentityReport Report);
public sealed record EspnDepthIdentityReviewPage(long RunId, IReadOnlyList<EspnDepthIdentityReview> Teams);
public sealed record BindEspnDepthIdentitiesRequest(long ExpectedSnapshotId, EspnIdentityBindings Bindings);

public interface IEspnDepthIdentityReviewService
{
    Task<EspnDepthIdentityReviewPage> GetAsync(long runId, CancellationToken cancellationToken = default);
    Task<EspnDepthIdentityReview> BindAsync(long runId, long teamSeasonId, BindEspnDepthIdentitiesRequest request,
        CancellationToken cancellationToken = default);
}

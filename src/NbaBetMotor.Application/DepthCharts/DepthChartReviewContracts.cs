namespace NbaBetMotor.Application.DepthCharts;

public sealed record SaveDepthChartReviewRequest(long ExpectedSourceVersionId, long? ExpectedRevisionId,
    long? ExpectedReviewId, string Status, string? Notes = null);
public sealed record DepthChartReviewResponse(long TeamSeasonId, long? CurrentSourceVersionId,
    long? LayoutRevisionId, long? ReviewId, string Status, string? LastStatus, bool IsStale,
    DateTimeOffset? ReviewedAt, string? Notes, DateTimeOffset? UpdatedAt);
public sealed record DepthChartReviewSeason(short SeasonEndYear, string Label);
public sealed record DepthChartReviewSummary(int Total, int WithChart, int Reviewed, int NeedsChanges, int Pending);
public sealed record DepthChartReviewTeam(DepthChartTeamResponse Team, DepthChartReviewResponse Review);
public sealed record DepthChartReviewsResponse(short? SeasonEndYear, IReadOnlyList<DepthChartReviewSeason> Seasons,
    DepthChartReviewSummary Summary, IReadOnlyList<DepthChartReviewTeam> Items);

public interface IDepthChartReviewService
{
    Task<DepthChartReviewsResponse> GetSeasonAsync(short? seasonEndYear = null, CancellationToken cancellationToken = default);
    Task<DepthChartReviewResponse> GetAsync(long teamSeasonId, CancellationToken cancellationToken = default);
    Task<DepthChartReviewResponse> SaveAsync(long teamSeasonId, SaveDepthChartReviewRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class DepthChartReviewConflictException(string message) : Exception(message);
public sealed class DepthChartReviewValidationException(string message) : ArgumentException(message);

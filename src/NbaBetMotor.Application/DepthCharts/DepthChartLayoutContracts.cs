namespace NbaBetMotor.Application.DepthCharts;

public sealed record DepthChartLayoutPlacement(Guid CardId, long PlayerId, string PositionCode, int Order);
public sealed record SaveDepthChartLayoutRequest(long? ExpectedRevisionId, long ExpectedSourceVersionId,
    long BaseSourceVersionId, IReadOnlyList<DepthChartLayoutPlacement> Placements);
public sealed record ResetDepthChartLayoutRequest(long? ExpectedRevisionId, long ExpectedSourceVersionId);
public sealed record DepthChartLayoutTeam(long TeamSeasonId, short SeasonEndYear, string TeamName, string? BrefCode);
public sealed record DepthChartLayoutCard(Guid CardId, long PlayerId, string PlayerName, string PositionCode, int Order);
public sealed record DepthChartLayoutResponse(DepthChartLayoutTeam Team, long? LayoutRevisionId,
    long CurrentSourceVersionId, long BaseSourceVersionId, string Mode, bool NewSourceAvailable,
    IReadOnlyList<DepthChartLayoutCard> Cards, IReadOnlyList<DepthChartLayoutCard> SourceCards,
    string Provider = "basketball_reference", string? SourceUrl = null, DateTimeOffset? FetchedAt = null);

public interface IDepthChartLayoutService
{
    Task<DepthChartLayoutResponse> GetAsync(long teamSeasonId, CancellationToken cancellationToken = default);
    Task<DepthChartLayoutResponse> SaveAsync(long teamSeasonId, SaveDepthChartLayoutRequest request, CancellationToken cancellationToken = default);
    Task<DepthChartLayoutResponse> ResetAsync(long teamSeasonId, ResetDepthChartLayoutRequest request, CancellationToken cancellationToken = default);
}

public sealed class DepthChartLayoutConflictException(string message) : Exception(message);
public sealed class DepthChartLayoutValidationException(string message) : ArgumentException(message);

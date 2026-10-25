namespace NbaBetMotor.Application.Listing;

public sealed record ListSeasonOption(short SeasonEndYear, string Label);
public sealed record ListTeamOption(long TeamSeasonId, long FranchiseId, short SeasonEndYear,
    string? BrefCode, string Name);
public sealed record ListFilterOptionsResponse(IReadOnlyList<ListSeasonOption> Seasons,
    IReadOnlyList<ListTeamOption> Teams);

public interface IListFilterOptionsQueryService
{
    Task<ListFilterOptionsResponse> GetBoxScoreOptionsAsync(int? seasonEndYear = null, CancellationToken cancellationToken = default);
    Task<ListFilterOptionsResponse> GetReviewOptionsAsync(int? seasonEndYear = null, CancellationToken cancellationToken = default);
}

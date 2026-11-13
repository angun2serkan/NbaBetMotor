namespace NbaBetMotor.Application.PlayerCards.Generation;

public sealed record PlayerCardArchiveSeason(int SeasonEndYear, string Label, int AnnualPublicationCount,
    int DailyPublicationCount, int HistoricalDatasetCount);
public sealed record PlayerCardArchiveOptions(IReadOnlyList<PlayerCardArchiveSeason> Seasons);
public sealed record PlayerCardArchivePage<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

public interface IPlayerCardArchiveService
{
    Task<PlayerCardArchiveOptions> GetOptionsAsync(CancellationToken token = default);
}

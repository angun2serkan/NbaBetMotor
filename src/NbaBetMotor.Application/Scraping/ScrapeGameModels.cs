using NbaBetMotor.Domain.Entities;
namespace NbaBetMotor.Application.Scraping;
public sealed record ScrapeGameSummary(int Total, int Saved, int AlreadySaved, int Failed,
    int Pending, int Processing, int Interrupted, int NotReady, int NeedsReview = 0)
{
    public int SavedTotal => Saved + AlreadySaved;
    public int UnsavedTotal => Total - SavedTotal;
    public ScrapeProgress ToProgress(string runStatus) => new(
        runStatus == "running" ? "processing_games" : "finished", Total, Saved,
        AlreadySaved + NotReady + NeedsReview, Failed, null, null);
}
public sealed record ScrapeGamePage(IReadOnlyList<ScrapeRunGame> Items, int Page, int PageSize, int Total,
    ScrapeGameSummary Summary);
public sealed record CompletedGame(long GameId, string BrefGameId, string AwayBrefCode, string HomeBrefCode,
    int AwayScore, int HomeScore, long? SourceRunId, bool NeedsReview = false)
{
    public bool Matches(ParsedScheduleGame row) => row.AwayTeam.BrefCode == AwayBrefCode &&
        row.HomeTeam.BrefCode == HomeBrefCode && row.AwayScore == AwayScore && row.HomeScore == HomeScore;
}

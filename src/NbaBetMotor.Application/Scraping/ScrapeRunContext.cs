namespace NbaBetMotor.Application.Scraping;

public sealed record ScrapeRunContext(
    long RunId,
    long SeasonId,
    short SeasonEndYear,
    string Mode,
    string ParserVersion,
    DateOnly? FromDate,
    DateOnly? ToDate,
    bool ForceRefresh = false,
    string[]? TargetGameKeys = null)
{
    public Uri ScheduleUrl => new($"https://www.basketball-reference.com/leagues/NBA_{SeasonEndYear}_games.html");
}

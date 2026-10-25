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
    string[]? TargetGameKeys = null,
    string Provider = NbaBetMotor.Domain.Constants.SourceProviders.BasketballReference,
    string? SourceGameUrl = null)
{
    public Uri ScheduleUrl => new($"https://www.basketball-reference.com/leagues/NBA_{SeasonEndYear}_games.html");
}

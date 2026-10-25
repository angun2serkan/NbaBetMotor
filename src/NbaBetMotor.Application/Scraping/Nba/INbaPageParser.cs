namespace NbaBetMotor.Application.Scraping.Nba;

public interface INbaPageParser
{
    ParsedNbaGame Parse(string html, Uri sourceUrl, string expectedSourceGameId, short expectedSeasonEndYear);
}

using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
namespace NbaBetMotor.Application.Abstractions.Scraping;
public interface IBoxScoreHtmlParser
{
    string ClassifyGame(string html);
    IReadOnlyList<Player> GetPlayers(string html);
    GameImportBatch Parse(string html, BoxScoreParseContext context);
}

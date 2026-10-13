using NbaBetMotor.Domain.Entities;
namespace NbaBetMotor.Application.Abstractions.Scraping;
public interface IPlayerProfileHtmlParser
{
    Player Parse(string html, Uri sourceUrl);
}

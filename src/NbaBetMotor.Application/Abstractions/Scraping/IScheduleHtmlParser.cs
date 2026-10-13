using NbaBetMotor.Application.Scraping;
namespace NbaBetMotor.Application.Abstractions.Scraping;
public interface IScheduleHtmlParser
{
    ParsedSchedulePage Parse(string html, Uri sourceUrl, short seasonEndYear);
}

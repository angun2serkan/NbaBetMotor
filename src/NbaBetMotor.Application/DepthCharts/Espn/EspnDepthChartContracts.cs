using NbaBetMotor.Application.Scraping;

namespace NbaBetMotor.Application.DepthCharts.Espn;

public interface IEspnClient
{
    Task<FetchedDocument> FetchAsync(Uri url, CancellationToken cancellationToken = default);
}

public interface IEspnDepthChartParser
{
    string ParserVersion { get; }
    ParsedEspnTeamCatalog ParseCatalog(string html, Uri sourceUrl, short seasonEndYear);
    ParsedEspnDepthChart Parse(string html, Uri sourceUrl, short seasonEndYear, string expectedTeamId, string expectedTeamName);
}

public sealed record ParsedEspnCatalogTeam(string EspnTeamId, string Code, string Name, string SourceUrl);
public sealed record ParsedEspnTeamCatalog(IReadOnlyList<ParsedEspnCatalogTeam> Teams, string ContentSha256);
public sealed record ParsedEspnDepthChartEntry(string EspnAthleteId, string PlayerName, string PositionCode, short SourceOrder);
public sealed record ParsedEspnDepthChart(string EspnTeamId, string TeamName, short SeasonEndYear,
    IReadOnlyList<ParsedEspnDepthChartEntry> Entries, string ContentSha256);

namespace NbaBetMotor.Application.DepthCharts;

public interface ITeamCatalogHtmlParser
{
    string ParserVersion { get; }
    ParsedTeamCatalog Parse(string html, Uri sourceUrl, short seasonEndYear);
}

public interface IDepthChartHtmlParser
{
    string ParserVersion { get; }
    ParsedDepthChart Parse(string html, Uri sourceUrl, short seasonEndYear, string brefCode, string teamName);
}

public sealed record ParsedCatalogTeam(string BrefCode, string Name, string SourceUrl, string Conference);
public sealed record ParsedTeamCatalog(IReadOnlyList<ParsedCatalogTeam> Teams, string ContentSha256);
public sealed record DepthChartWarning(string PositionCode, short SourceOrder, string Field, string? RawValue, string Reason);
public sealed record ParsedDepthChartEntry(string PlayerBrefId, string PlayerName, string PositionCode,
    short SourceOrder, string PositionRaw, decimal? MinutesPlayed, decimal? PointsPerGame,
    decimal? ReboundsPerGame, decimal? AssistsPerGame, decimal? WinShares, string SourceStatsRaw);
public sealed record ParsedDepthChart(IReadOnlyList<ParsedDepthChartEntry> Entries,
    IReadOnlyList<DepthChartWarning> Warnings, string ContentSha256);

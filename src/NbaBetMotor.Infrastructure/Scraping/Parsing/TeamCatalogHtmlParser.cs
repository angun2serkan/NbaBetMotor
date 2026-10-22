using System.Globalization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using NbaBetMotor.Application.DepthCharts;

namespace NbaBetMotor.Infrastructure.Scraping.Parsing;

public sealed partial class TeamCatalogHtmlParser : ITeamCatalogHtmlParser
{
    public string ParserVersion => "bref-team-catalog-v1";

    public ParsedTeamCatalog Parse(string html, Uri sourceUrl, short seasonEndYear)
    {
        var document = DepthChartSourceIdentity.Load(html, sourceUrl, seasonEndYear,
            $"/leagues/NBA_{seasonEndYear}.html", $"{DepthChartSourceIdentity.SeasonLabel(seasonEndYear)} NBA Season Summary");
        var teams = new List<ParsedCatalogTeam>();
        foreach (var (suffix, conference) in new[] { ("E", "Eastern"), ("W", "Western") })
        {
            var primary = ReadTable(document, $"confs_standings_{suffix}", seasonEndYear, conference, sourceUrl);
            var corroborating = ReadTable(document, $"divs_standings_{suffix}", seasonEndYear, conference, sourceUrl);
            if (!primary.OrderBy(x => x.BrefCode).SequenceEqual(corroborating.OrderBy(x => x.BrefCode)))
                throw new InvalidDataException("Conference and division standings disagree about the full season team catalog.");
            teams.AddRange(primary);
        }
        if (teams.Select(x => x.BrefCode).Distinct(StringComparer.Ordinal).Count() != teams.Count)
            throw new InvalidDataException("The season catalog contains duplicate team identities across conferences.");
        var ordered = teams.OrderBy(x => x.BrefCode, StringComparer.Ordinal).ToArray();
        return new ParsedTeamCatalog(ordered, DepthChartSourceIdentity.Hash(new { seasonEndYear, Teams = ordered }));
    }

    private static ParsedCatalogTeam[] ReadTable(HtmlDocument document, string id, short year, string conference, Uri sourceUrl)
    {
        var table = document.DocumentNode.SelectSingleNode($"//table[@id='{id}']")
            ?? throw new InvalidDataException($"The season page is missing the complete {id} standings table.");
        var rows = table.SelectNodes("./tbody/tr | ./tr") ?? throw new InvalidDataException("The season standings have no team rows.");
        var teams = new List<ParsedCatalogTeam>();
        foreach (var row in rows)
        {
            if (row.GetAttributeValue("class", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("thead")) continue;
            var cell = row.SelectSingleNode("./th[@data-stat='team_name'] | ./td[@data-stat='team_name']");
            if (cell is null) throw new InvalidDataException("A standings row is missing its team identity.");
            var links = cell.SelectNodes(".//a[@href]");
            if (links?.Count != 1 || !Uri.TryCreate(sourceUrl, HtmlEntity.DeEntitize(links[0].GetAttributeValue("href", "")), out var teamUrl)
                || !ScheduleHtmlParser.IsAllowedSourceUrl(teamUrl) || teamUrl.Query.Length != 0 || teamUrl.Fragment.Length != 0)
                throw new InvalidDataException("A standings row has an invalid team link.");
            var match = TeamPath().Match(teamUrl.AbsolutePath);
            var name = HtmlSourceDocument.Text(links[0]);
            if (!match.Success || match.Groups["year"].Value != year.ToString(CultureInfo.InvariantCulture) || name.Length == 0)
                throw new InvalidDataException("A standings team does not identify the requested NBA season.");
            teams.Add(new ParsedCatalogTeam(match.Groups["code"].Value, name, teamUrl.AbsoluteUri, conference));
        }
        if (teams.Count == 0 || teams.Select(x => x.BrefCode).Distinct(StringComparer.Ordinal).Count() != teams.Count)
            throw new InvalidDataException("The season standings are empty or contain duplicate teams.");
        return teams.ToArray();
    }

    [GeneratedRegex(@"^/teams/(?<code>[A-Z]{3})/(?<year>\d{4})\.html$")]
    private static partial Regex TeamPath();
}

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using NbaBetMotor.Application.DepthCharts.Espn;

namespace NbaBetMotor.Infrastructure.Scraping.Espn;

/// <summary>Reads ESPN's literal page JSON and verifies its five-position table against the visible HTML.</summary>
public sealed partial class EspnDepthChartParser : IEspnDepthChartParser
{
    private static readonly string[] Positions = ["PG", "SG", "SF", "PF", "C"];
    private static readonly string[] Headers = ["Starter", "2nd", "3rd", "4th", "5th"];
    public string ParserVersion => "espn-depth-chart-v1";

    public ParsedEspnTeamCatalog ParseCatalog(string html, Uri sourceUrl, short seasonEndYear)
    {
        using var page = Load(html, sourceUrl, seasonEndYear);
        var teams = ReadCatalog(page, sourceUrl);
        return new ParsedEspnTeamCatalog(teams, Hash(new
        {
            seasonEndYear, Provider = "espn", Teams = teams.Select(x => new { x.EspnTeamId, x.Code }).OrderBy(x => x.EspnTeamId, StringComparer.Ordinal)
        }));
    }

    public ParsedEspnDepthChart Parse(string html, Uri sourceUrl, short seasonEndYear, string expectedTeamId, string expectedTeamName)
    {
        ValidateId(expectedTeamId);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedTeamName);
        using var page = Load(html, sourceUrl, seasonEndYear);
        var team = Property(page.Depth, "team");
        var teamId = String(team, "id");
        var teamName = String(team, "displayName");
        if (teamId != expectedTeamId || teamName != expectedTeamName)
            throw Invalid("The ESPN depth-chart team does not match the requested source team.");

        var wrappers = page.Html.DocumentNode.SelectNodes("//div[contains(concat(' ', normalize-space(@class), ' '), ' nfl-depth-table ')]");
        if (wrappers?.Count != 1) throw Invalid("The ESPN page must contain one depth-chart section.");
        var tables = wrappers[0].SelectNodes(".//table");
        if (tables?.Count != 2) throw Invalid("The ESPN depth chart must contain its paired position and player tables.");
        var positionRows = Rows(tables[0]);
        var playerRows = Rows(tables[1]);
        if (positionRows.Count != 5 || playerRows.Count != 5) throw Invalid("The ESPN depth chart must contain all five distinct positions.");
        var headers = tables[1].SelectNodes("./thead/tr/th");
        if (headers?.Count != Headers.Length || !headers.Select(Text).SequenceEqual(Headers))
            throw Invalid("The ESPN depth-chart preference columns are unsupported.");
        var groups = Array(Property(page.Depth, "dethTeamGroups"));
        if (groups.Length != 1 || String(groups[0], "name") != "Depth Chart") throw Invalid("The ESPN depth chart contains an unsupported grouping.");
        var sourceRows = Array(Property(groups[0], "rows"));
        if (sourceRows.Length != Positions.Length) throw Invalid("The ESPN page data must contain all five distinct positions.");

        var entries = new List<ParsedEspnDepthChartEntry>();
        for (var rowIndex = 0; rowIndex < Positions.Length; rowIndex++)
        {
            var position = Positions[rowIndex];
            var positionCells = positionRows[rowIndex].SelectNodes("./td");
            var cells = playerRows[rowIndex].SelectNodes("./td");
            if (positionCells?.Count != 1 || Text(positionCells[0]) != position || cells?.Count != Headers.Length
                || positionRows[rowIndex].GetAttributeValue("data-idx", "") != rowIndex.ToString(CultureInfo.InvariantCulture)
                || playerRows[rowIndex].GetAttributeValue("data-idx", "") != rowIndex.ToString(CultureInfo.InvariantCulture))
                throw Invalid("The ESPN position and player rows are missing, reordered or incomplete.");
            var values = Array(sourceRows[rowIndex]);
            if (values.Length is < 1 or > 61 || values[0].ValueKind != JsonValueKind.String || values[0].GetString() != position)
                throw Invalid("The ESPN JSON position rows do not match the visible chart.");
            var identities = new HashSet<string>(StringComparer.Ordinal);
            for (var index = 0; index < Headers.Length; index++)
            {
                var cell = cells[index];
                var links = cell.SelectNodes(".//a");
                var source = index + 1 < values.Length ? values[index + 1] : default;
                if (Empty(source))
                {
                    if (links is { Count: > 0 } || Text(cell) is not ("-" or "—" or ""))
                        throw Invalid("An ESPN empty preference differs between JSON and HTML.");
                    continue;
                }
                if (links?.Count != 1 || source.ValueKind != JsonValueKind.Object)
                    throw Invalid("An ESPN player preference has an unsupported cell layout.");
                var athleteId = AthleteId(String(source, "href"));
                var name = String(source, "displayName");
                if (String(source, "uid") != $"s:40~l:46~a:{athleteId}" || Text(links[0]) != name
                    || AthleteId(HtmlEntity.DeEntitize(links[0].GetAttributeValue("href", ""))) != athleteId
                    || !identities.Add(athleteId))
                    throw Invalid("The ESPN player identity is invalid, duplicated within a position or inconsistent with HTML.");
                entries.Add(new ParsedEspnDepthChartEntry(athleteId, name, position, checked((short)(index + 1))));
            }
        }
        if (entries.Count == 0) throw Invalid("An empty ESPN chart cannot replace an existing depth chart.");
        return new ParsedEspnDepthChart(teamId, teamName, seasonEndYear, entries, Hash(new
        {
            seasonEndYear, Provider = "espn", teamId,
            Entries = entries.Select(x => new { x.EspnAthleteId, x.PositionCode, x.SourceOrder })
        }));
    }

    private static Page Load(string html, Uri sourceUrl, short seasonEndYear)
    {
        EspnSourceAddress.ValidateSeason(seasonEndYear);
        var code = EspnSourceAddress.ValidateTeamDepthUrl(sourceUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(html);
        if (Encoding.UTF8.GetByteCount(html) > EspnClient.MaxBodyBytes) throw Invalid("The ESPN HTML exceeds the supported size.");
        var document = new HtmlDocument();
        document.LoadHtml(html);
        var scripts = document.DocumentNode.SelectNodes("//script")?.AsEnumerable() ?? Enumerable.Empty<HtmlNode>();
        var matches = scripts.SelectMany(script => StateAssignment().Matches(script.InnerHtml).Select(match => (script, match))).ToArray();
        if (matches.Length != 1) throw Invalid("The ESPN page must contain one literal page-data assignment.");
        var jsonStart = matches[0].match.Index + matches[0].match.Length;
        JsonDocument state;
        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(matches[0].script.InnerHtml[jsonStart..]), new JsonReaderOptions { MaxDepth = 80 });
            state = JsonDocument.ParseValue(ref reader);
        }
        catch (JsonException exception) { throw new InvalidDataException("The ESPN literal page JSON is invalid.", exception); }
        try
        {
            RejectDuplicateProperties(state.RootElement);
            var page = Property(state.RootElement, "page");
            var depth = Property(Property(page, "content"), "depth");
            var metadata = Property(depth, "metadata");
            if (!Integer(metadata, "year", seasonEndYear)
                || String(metadata, "seasonSummary") != "2026-27" || String(metadata, "name") != "Regular Season"
                || !Integer(metadata, "type", 2))
                throw Invalid("ESPN source season does not match the enabled 2026–27 regular season.");
            var sourceHeaders = Array(Property(metadata, "headers"));
            if (sourceHeaders.Length != 6 || !sourceHeaders.Skip(1).Select(x => String(x, "text")).SequenceEqual(Headers))
                throw Invalid("The ESPN page-data preference columns are unsupported.");
            var team = Property(depth, "team");
            ValidateId(String(team, "id"));
            var name = String(team, "displayName");
            if (String(team, "abbrev").ToLowerInvariant() != code) throw Invalid("ESPN source URL and team code differ.");
            var titles = document.DocumentNode.SelectNodes("//head/title");
            var headings = document.DocumentNode.SelectNodes("//h1[contains(concat(' ', normalize-space(@class), ' '), ' headline__h1 ')]");
            var title = $"{name} 2026-27 NBA Depth Chart - ESPN";
            if (titles?.Count != 1 || Text(titles[0]) != title || String(Property(page, "meta"), "title") != title
                || headings?.Count != 1 || Text(headings[0]) != $"{name} Depth Chart"
                || String(metadata, "pageHeading") != $"{name} Depth Chart")
                throw Invalid("The ESPN season/team page title is missing or inconsistent.");
            if (!Uri.TryCreate(String(Property(page, "meta"), "canonical"), UriKind.Absolute, out var canonical))
                throw Invalid("The ESPN canonical URL is invalid.");
            if (EspnSourceAddress.ValidateTeamDepthUrl(canonical) != code) throw Invalid("The ESPN canonical page points to a different team.");
            return new Page(document, state, depth);
        }
        catch { state.Dispose(); throw; }
    }

    private static IReadOnlyList<ParsedEspnCatalogTeam> ReadCatalog(Page page, Uri sourceUrl)
    {
        var current = Property(page.Depth, "team");
        var code = EspnSourceAddress.ValidateTeamDepthUrl(sourceUrl);
        var currentTeam = new ParsedEspnCatalogTeam(String(current, "id"), code.ToUpperInvariant(), String(current, "displayName"), sourceUrl.AbsoluteUri);
        var result = new List<ParsedEspnCatalogTeam> { currentTeam };
        foreach (var option in Array(Property(page.Depth, "teams")))
        {
            if (option.TryGetProperty("hidden", out var hidden) && hidden.ValueKind == JsonValueKind.True) continue;
            var id = String(option, "id");
            ValidateId(id);
            if (String(option, "value") != id) throw Invalid("An ESPN team option has inconsistent identity fields.");
            var url = new Uri(sourceUrl, String(option, "url"));
            result.Add(new ParsedEspnCatalogTeam(id, EspnSourceAddress.ValidateTeamDepthUrl(url).ToUpperInvariant(), String(option, "label"), url.AbsoluteUri));
        }
        if (result.Count != 30 || result.Select(x => x.EspnTeamId).Distinct(StringComparer.Ordinal).Count() != 30
            || result.Select(x => x.Code).Distinct(StringComparer.Ordinal).Count() != 30 || result.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() != 30)
            throw Invalid("The ESPN catalog must contain all 30 distinct NBA teams.");
        var selects = page.Html.DocumentNode.SelectNodes("//select[option[@data-url='/nba/team/depthchart']]");
        if (selects?.Count != 1) throw Invalid("The visible ESPN team selector is missing or duplicated.");
        var options = selects[0].SelectNodes("./option[@value!='Selected']");
        if (options?.Count != 29) throw Invalid("The visible ESPN selector must contain the other 29 NBA teams.");
        foreach (var option in options)
        {
            var id = option.GetAttributeValue("value", "");
            var candidate = result.SingleOrDefault(x => x.EspnTeamId == id);
            var optionUrl = new Uri(sourceUrl, option.GetAttributeValue("data-url", ""));
            if (candidate is null || candidate.EspnTeamId == currentTeam.EspnTeamId || candidate.Name != Text(option)
                || candidate.Code != EspnSourceAddress.ValidateTeamDepthUrl(optionUrl).ToUpperInvariant())
                throw Invalid("The ESPN visible selector and literal team catalog differ.");
        }
        if (options.Select(x => x.GetAttributeValue("value", "")).Distinct(StringComparer.Ordinal).Count() != 29)
            throw Invalid("The ESPN visible selector has duplicate teams.");
        return result.OrderBy(x => x.Name, StringComparer.Ordinal).ToArray();
    }

    private static string AthleteId(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps || url.Host != "www.espn.com"
            || url.Port != 443 || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0)
            throw Invalid("An ESPN athlete link is invalid.");
        var match = AthletePath().Match(url.AbsolutePath);
        if (!match.Success) throw Invalid("An ESPN athlete identity is missing.");
        return match.Groups["id"].Value;
    }

    private static bool Empty(JsonElement value) => value.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
        || value.ValueKind == JsonValueKind.String && value.GetString() is "" or "-" or "—"
        || value.ValueKind == JsonValueKind.Object && !value.EnumerateObject().Any();
    private static List<HtmlNode> Rows(HtmlNode table) => table.SelectNodes("./tbody/tr")?.ToList() ?? [];
    private static string Text(HtmlNode node) => Regex.Replace(HtmlEntity.DeEntitize(node.InnerText), @"\s+", " ").Trim();
    private static JsonElement Property(JsonElement parent, string name) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value)
        ? value : throw Invalid($"ESPN page data is missing '{name}'.");
    private static string String(JsonElement parent, string name)
    {
        var value = Property(parent, name);
        return value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()! : throw Invalid($"ESPN page data has an invalid '{name}'.");
    }
    private static JsonElement[] Array(JsonElement value) => value.ValueKind == JsonValueKind.Array
        ? value.EnumerateArray().ToArray() : throw Invalid("An ESPN page-data array is invalid.");
    private static bool Integer(JsonElement parent, string name, int expected)
    {
        var value = Property(parent, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number == expected;
    }
    private static void ValidateId(string id)
    {
        if (!NumericId().IsMatch(id)) throw new ArgumentException("ESPN identity must contain a positive decimal ID.", nameof(id));
    }
    private static void RejectDuplicateProperties(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw Invalid("ESPN page JSON contains duplicate properties.");
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
            foreach (var item in element.EnumerateArray()) RejectDuplicateProperties(item);
    }
    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value))).ToLowerInvariant();
    private static InvalidDataException Invalid(string message) => new(message);
    private sealed record Page(HtmlDocument Html, JsonDocument State, JsonElement Depth) : IDisposable
    {
        public void Dispose() => State.Dispose();
    }
    [GeneratedRegex(@"window\s*\[\s*(?:'__espnfitt__'|""__espnfitt__"")\s*\]\s*=\s*")]
    private static partial Regex StateAssignment();
    [GeneratedRegex(@"^/nba/player/_/id/(?<id>[1-9][0-9]{0,11})(?:/[a-z0-9-]+)?/?$")]
    private static partial Regex AthletePath();
    [GeneratedRegex(@"^[1-9][0-9]{0,11}$")]
    private static partial Regex NumericId();
}

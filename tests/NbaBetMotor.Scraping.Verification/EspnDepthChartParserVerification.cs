using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using HtmlAgilityPack;
using NbaBetMotor.Infrastructure.Scraping.Espn;

static class EspnDepthChartParserVerification
{
    private static readonly Uri Source = EspnSourceAddress.CatalogSeed;
    private static int _checks;

    public static void Run()
    {
        var html = Read();
        using var manifest = JsonDocument.Parse(ResourceText("manifest.json"));
        Check(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(html))).ToLowerInvariant() == manifest.RootElement.GetProperty("sha256").GetString(), "Captured ESPN HTML checksum");
        Check(manifest.RootElement.GetProperty("httpStatus").GetInt32() == 200, "Captured ESPN HTTP success evidence");
        var parser = new EspnDepthChartParser();
        var catalog = parser.ParseCatalog(html, Source, 2027);
        Check(catalog.Teams.Count == 30 && catalog.Teams.Select(x => x.EspnTeamId).Distinct().Count() == 30, "Full NBA catalog includes current team omitted from dropdown");
        Check(catalog.Teams.Single(x => x.EspnTeamId == "13").Code == "LAL" && catalog.Teams.Single(x => x.Code == "GS").Name == "Golden State Warriors", "ESPN provider identities retain their own abbreviations");
        var chart = Parse(html);
        Check(chart.Entries.Count == 23 && chart.Entries.All(x => x.SourceOrder is >= 1 and <= 5), "Captured chart has only requested rank placements");
        Check(chart.Entries.Single(x => x.PositionCode == "PG" && x.SourceOrder == 1) is { EspnAthleteId: "3945274", PlayerName: "Luka Doncic" }, "Starter maps to rank one and actual athlete ID");
        Check(chart.Entries.Where(x => x.PositionCode == "C").Select(x => x.SourceOrder).SequenceEqual(new short[] { 1, 2, 3 }), "Trailing blank center options remain empty");
        Check(chart.Entries.Count(x => x.EspnAthleteId == "4066457") == 2, "A player may appear in distinct positions");
        Check(chart.Entries.Count(x => x.PlayerName == "Cameron Carr") == 2 && chart.Entries.All(x => !x.PlayerName.EndsWith(" O", StringComparison.Ordinal)), "Out players remain options without injury suffix in their name");

        Reject(() => parser.Parse(html, Source, 2026, "13", "Los Angeles Lakers"), "Historical seasons cannot consume live ESPN data");
        Reject(() => parser.Parse(html, Source, 2028, "13", "Los Angeles Lakers"), "Future seasons cannot consume live ESPN data");
        Reject(() => parser.Parse(html, Source, 2027, "2", "Boston Celtics"), "Wrong expected team");
        Reject(() => parser.Parse(html, new Uri("https://www.espn.com/nba/team/depth/_/name/bos"), 2027, "13", "Los Angeles Lakers"), "Wrong URL team");
        Reject(() => Parse("<html><head><title>Access denied</title></head><body>Forbidden</body></html>"), "HTTP200 challenge body");
        Reject(() => Parse(ChangeState(html, root => Depth(root)["metadata"]!["year"] = 2028)), "Changed source season metadata");
        Reject(() => Parse(html.Replace("2026-27 NBA Depth Chart - ESPN", "2027-28 NBA Depth Chart - ESPN", StringComparison.Ordinal)), "Changed season title");
        Reject(() => Parse(ChangeState(html, root => Depth(root)["team"]!["id"] = "2")), "Changed JSON source team identity");
        Reject(() => parser.ParseCatalog(ChangeState(html, root => Depth(root)["teams"]!.AsArray().RemoveAt(1)), Source, 2027), "Partial catalog");

        var missingPosition = Html(html);
        Tables(missingPosition)[0].SelectSingleNode("./tbody/tr[last()]")!.Remove();
        Reject(() => Parse(missingPosition.DocumentNode.OuterHtml), "Missing position row cannot clear a chart");
        var reordered = Html(html);
        Tables(reordered)[0].SelectSingleNode("./tbody/tr[1]/td")!.InnerHtml = "SG";
        Reject(() => Parse(reordered.DocumentNode.OuterHtml), "Split table positions must retain correct row pairing");
        var extraRank = Html(html);
        Tables(extraRank)[1].SelectSingleNode("./tbody/tr[1]")!.AppendChild(HtmlNode.CreateNode("<td>-</td>"));
        Reject(() => Parse(extraRank.DocumentNode.OuterHtml), "Unsupported sixth preference");
        var changedPlayer = Html(html);
        Tables(changedPlayer)[1].SelectSingleNode("./tbody/tr[1]/td[1]//a")!.SetAttributeValue("href", "https://www.espn.com/nba/player/_/id/9999/wrong");
        Reject(() => Parse(changedPlayer.DocumentNode.OuterHtml), "DOM and JSON athlete IDs must agree");

        var withGap = Html(html);
        Tables(withGap)[1].SelectSingleNode("./tbody/tr[1]/td[2]")!.InnerHtml = "<span>-</span>";
        var gap = ChangeState(withGap.DocumentNode.OuterHtml, root => Rows(root)[0]![2] = null);
        Check(Parse(gap).Entries.Single(x => x.PositionCode == "PG" && x.EspnAthleteId == "4066457").SourceOrder == 3,
            "A middle blank does not shift the next player's source rank");

        var duplicate = Html(html);
        var playerCells = Tables(duplicate)[1].SelectSingleNode("./tbody/tr[1]")!.SelectNodes("./td");
        playerCells[1].InnerHtml = playerCells[0].InnerHtml;
        var duplicated = ChangeState(duplicate.DocumentNode.OuterHtml, root => Rows(root)[0]![2] = Rows(root)[0]![1]!.DeepClone());
        Reject(() => Parse(duplicated), "One athlete cannot occupy two ranks of the same source position");
        var injuryChanged = ChangeState(html, root => Rows(root)[0]![1]!["injuries"] = new JsonArray(new JsonObject { ["type"] = "ignored" }));
        Check(Parse(injuryChanged).ContentSha256 == chart.ContentSha256, "Injury/status changes do not change depth placement content");
        var blank = Html(html);
        foreach (var cell in Tables(blank)[1].SelectNodes("./tbody/tr/td")) cell.InnerHtml = "-";
        var blankHtml = ChangeState(blank.DocumentNode.OuterHtml, root =>
        {
            foreach (var row in Rows(root)) while (row!.AsArray().Count > 1) row.AsArray().RemoveAt(1);
        });
        Reject(() => Parse(blankHtml), "Completely empty charts cannot overwrite an existing source");
        Reject(() => Parse(html.Replace("\"year\":2027,\"headers\"", "\"year\":2027,\"year\":2027,\"headers\"", StringComparison.Ordinal)), "Ambiguous duplicate JSON properties");
        Console.WriteLine($"ESPN depth-chart parser verification passed: {_checks} assertions against captured HTTP200 HTML.");
    }

    internal static string Read()
    {
        using var stream = typeof(EspnDepthChartParserVerification).Assembly.GetManifestResourceStream("EspnDepthSources.espn-lal-2027-depth.html.gz")
            ?? throw new InvalidOperationException("Missing captured ESPN fixture.");
        using var gzip = new GZipStream(stream, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8);
        return reader.ReadToEnd();
    }
    private static string ResourceText(string name)
    {
        using var stream = typeof(EspnDepthChartParserVerification).Assembly.GetManifestResourceStream("EspnDepthSources." + name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    private static NbaBetMotor.Application.DepthCharts.Espn.ParsedEspnDepthChart Parse(string html) => new EspnDepthChartParser().Parse(html, Source, 2027, "13", "Los Angeles Lakers");
    private static HtmlDocument Html(string html) { var result = new HtmlDocument(); result.LoadHtml(html); return result; }
    private static HtmlNodeCollection Tables(HtmlDocument html) => html.DocumentNode.SelectNodes("//div[contains(concat(' ', normalize-space(@class), ' '), ' nfl-depth-table ')]//table");
    private static JsonNode Depth(JsonNode root) => root["page"]!["content"]!["depth"]!;
    private static JsonArray Rows(JsonNode root) => Depth(root)["dethTeamGroups"]![0]!["rows"]!.AsArray();
    private static string ChangeState(string html, Action<JsonNode> edit)
    {
        const string assignment = "window['__espnfitt__']=";
        var index = html.IndexOf(assignment, StringComparison.Ordinal) + assignment.Length;
        var bytes = Encoding.UTF8.GetBytes(html[index..]);
        var reader = new Utf8JsonReader(bytes);
        using var value = JsonDocument.ParseValue(ref reader);
        var end = Encoding.UTF8.GetString(bytes.AsSpan(0, (int)reader.BytesConsumed)).Length;
        var state = JsonNode.Parse(value.RootElement.GetRawText())!;
        edit(state);
        return html[..index] + state.ToJsonString() + html[(index + end)..];
    }
    private static void Check(bool value, string message)
    {
        if (!value) throw new InvalidOperationException("ESPN depth-chart parser: " + message);
        _checks++;
    }
    private static void Reject(Action action, string message)
    {
        try { action(); } catch (InvalidDataException) { _checks++; return; } catch (ArgumentException) { _checks++; return; }
        throw new InvalidOperationException("ESPN depth-chart parser should reject: " + message);
    }
}

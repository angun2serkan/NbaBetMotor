using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using HtmlAgilityPack;
using NbaBetMotor.Infrastructure.Scraping.Parsing;

static class DepthChartParserVerification
{
    public static void Run()
    {
        var catalog = new TeamCatalogHtmlParser();
        var parser = new DepthChartHtmlParser();
        using var manifest = JsonDocument.Parse(ReadResource("manifest.json"));
        foreach (var source in manifest.RootElement.EnumerateArray())
        {
            var body = ReadBytes(source.GetProperty("file").GetString()!);
            Check(Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant() == source.GetProperty("sha256").GetString(), "Captured source checksum");
            Check(source.GetProperty("httpStatus").GetInt32() == 200, "Captured source HTTP status");
        }
        foreach (short year in new short[] { 2023, 2027 })
        {
            var html = Read($"league-{year}.html");
            var result = catalog.Parse(html, League(year), year);
            Check(result.Teams.Count == 30 && result.Teams.Select(x => x.BrefCode).Distinct().Count() == 30, "Actual season catalog contains every team");
            Check(result.Teams.Count(x => x.Conference == "Eastern") == 15, "Actual conference structure");
            Check(result.Teams.Any(x => x.BrefCode == "CHI") && result.Teams.Any(x => x.BrefCode == "BOS"), "Unplayed teams are discoverable");
            Reject(() => catalog.Parse(html.Replace("id=\"confs_standings_W\"", "id=\"missing_west\""), League(year), year), "Partial conference catalog");
            var changed = Document(html);
            changed.DocumentNode.SelectSingleNode("//table[@id='confs_standings_E']//tbody/tr[1]")!.Remove();
            Reject(() => catalog.Parse(changed.DocumentNode.OuterHtml, League(year), year), "Conference/division membership mismatch");
            Reject(() => catalog.Parse(html.Replace($"/teams/BOS/{year}.html", $"/teams/BOS/{year - 1}.html"), League(year), year), "Wrong season team link");
        }
        var lalHtml = Read("lal-2023-depth.html");
        var lalUrl = Team("LAL", 2023);
        var lal = parser.Parse(lalHtml, lalUrl, 2023, "LAL", "Los Angeles Lakers");
        Check(lal.Entries.Count == 24 && lal.Warnings.Count == 0, "Actual traded-team chart entries");
        Check(lal.Entries.Single(x => x.PlayerBrefId == "westbru01").SourceOrder == 2, "Source ordering is preserved");
        Check(lal.Entries.Single(x => x.PlayerBrefId == "nunnke01").WinShares == -0.2m, "Negative Win Shares remain valid");
        Check(lal.Entries.Single(x => x.PlayerBrefId == "schrode01").MinutesPlayed == 1986m, "MP remains source minutes");
        Check(parser.Parse(Read("bos-2024-depth.html"), Team("BOS", 2024), 2024, "BOS", "Boston Celtics").Entries.Count == 19, "Second actual historical chart");
        var current = parser.Parse(Read("bos-2027-depth.html"), Team("BOS", 2027), 2027, "BOS", "Boston Celtics");
        Check(current.Entries.Count == 11 && current.Entries.All(x => x.PositionCode != "SF"), "A present empty position is valid");
        var unplayed = parser.Parse(Read("chi-2027-depth.html"), Team("CHI", 2027), 2027, "CHI", "Chicago Bulls");
        Check(unplayed.Entries.Count == 0 && unplayed.Warnings.Count == 0, "Five complete empty groups are a valid unplayed-team summary");

        Reject(() => parser.Parse(lalHtml, Team("BOS", 2023), 2023, "BOS", "Boston Celtics"), "Mismatched chart identity");
        Reject(() => parser.Parse("<html><h1>Just a moment...</h1></html>", lalUrl, 2023, "LAL", "Los Angeles Lakers"), "HTTP 200 challenge body");
        Reject(() => parser.Parse(lalHtml.Replace("id=\"depth_chart_5\"", "id=\"missing_center\""), lalUrl, 2023, "LAL", "Los Angeles Lakers"), "Missing position differs from valid empty position");
        Reject(() => parser.Parse(lalHtml.Replace("/players/s/schrode01.html", "/players/s/invalid.html"), lalUrl, 2023, "LAL", "Los Angeles Lakers"), "Unresolvable player link");
        Reject(() => parser.Parse(lalHtml.Replace("1986 MP", "1986 minutes"), lalUrl, 2023, "LAL", "Los Angeles Lakers"), "Unrecognized statistic layout");
        var warning = parser.Parse(lalHtml.Replace("1986 MP", "-1986 MP"), lalUrl, 2023, "LAL", "Los Angeles Lakers");
        Check(warning.Entries[0].MinutesPlayed is null && warning.Warnings.Single().RawValue == "-1986", "Invalid number preserves warning and raw source");
        var empty = parser.Parse(lalHtml.Replace("1986 MP", "— MP"), lalUrl, 2023, "LAL", "Los Angeles Lakers");
        Check(empty.Entries[0].MinutesPlayed is null && empty.Warnings.Count == 0, "Missing statistic differs from zero");
        var normalized = parser.Parse(lalHtml.Replace("1986 MP", "1,986.000 MP").Replace("12.6 Pts", "12.600 Pts"), lalUrl, 2023, "LAL", "Los Angeles Lakers");
        Check(normalized.ContentSha256 == lal.ContentSha256, "Canonical numbers ignore formatting differences");
        Check(parser.Parse(lalHtml.Replace("Dennis Schröder", "A source display name"), lalUrl, 2023, "LAL", "Los Angeles Lakers").ContentSha256 == lal.ContentSha256, "Display name does not change identity/stat content hash");
        var wrapped = Document(lalHtml);
        var chart = wrapped.DocumentNode.SelectSingleNode("//div[@id='div_depth_chart']")!;
        chart.ParentNode.ReplaceChild(wrapped.CreateComment("<!--" + chart.OuterHtml + "-->"), chart);
        Check(parser.Parse(wrapped.DocumentNode.OuterHtml, lalUrl, 2023, "LAL", "Los Angeles Lakers").ContentSha256 == lal.ContentSha256, "Comment-wrapped depth section");
        var repeated = Document(lalHtml);
        var firstGroup = repeated.DocumentNode.SelectSingleNode("//div[@id='depth_chart_1']//td")!;
        firstGroup.InnerHtml += firstGroup.InnerHtml;
        Reject(() => parser.Parse(repeated.DocumentNode.OuterHtml, lalUrl, 2023, "LAL", "Los Angeles Lakers"), "Duplicate player within one position");
        var multi = Document(lalHtml);
        var sg = multi.DocumentNode.SelectSingleNode("//div[@id='depth_chart_2']//td")!;
        sg.InnerHtml += "<a href='/players/s/schrode01.html'>Dennis Schröder</a><br><span>1986 MP, 12.6 Pts/2.5 Reb/4.5 Ast, 2.8 WS</span><br>";
        Check(parser.Parse(multi.DocumentNode.OuterHtml, lalUrl, 2023, "LAL", "Los Angeles Lakers").Entries.Count == 25, "Same player in distinct source positions is supported");
        Console.WriteLine("Depth chart source/parser verification passed: six captured HTTP 200 pages, complete catalogs, historical/current/empty charts and malformed-source guards.");
    }

    internal static string Read(string filename) => System.Text.Encoding.UTF8.GetString(ReadBytes(filename));
    private static byte[] ReadBytes(string filename)
    {
        using var source = typeof(DepthChartParserVerification).Assembly.GetManifestResourceStream("DepthChartSources." + filename + ".gz")
            ?? throw new InvalidOperationException("Missing captured HTML fixture: " + filename);
        using var gzip = new GZipStream(source, CompressionMode.Decompress);
        using var bytes = new MemoryStream();
        gzip.CopyTo(bytes);
        return bytes.ToArray();
    }
    private static string ReadResource(string filename)
    {
        using var stream = typeof(DepthChartParserVerification).Assembly.GetManifestResourceStream("DepthChartSources." + filename)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
    private static HtmlDocument Document(string html) { var d = new HtmlDocument(); d.LoadHtml(html); return d; }
    private static Uri League(short year) => new($"https://www.basketball-reference.com/leagues/NBA_{year}.html");
    private static Uri Team(string code, short year) => new($"https://www.basketball-reference.com/teams/{code}/{year}_depth.html");
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException("Depth chart verification: " + message); }
    private static void Reject(Action action, string message)
    {
        try { action(); } catch (InvalidDataException) { return; } catch (ArgumentException) { return; }
        throw new InvalidOperationException("Depth chart verification should reject: " + message);
    }
}

using System.Globalization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using NbaBetMotor.Application.DepthCharts;

namespace NbaBetMotor.Infrastructure.Scraping.Parsing;

public sealed partial class DepthChartHtmlParser : IDepthChartHtmlParser
{
    private static readonly (string Code, string Caption)[] Positions =
        [("PG", "Point Guard"), ("SG", "Shooting Guard"), ("SF", "Small Forward"), ("PF", "Power Forward"), ("C", "Center")];
    public string ParserVersion => "bref-depth-chart-v1";

    public ParsedDepthChart Parse(string html, Uri sourceUrl, short seasonEndYear, string brefCode, string teamName)
    {
        if (!Regex.IsMatch(brefCode, "^[A-Z]{3}$")) throw new ArgumentException("Invalid team code.", nameof(brefCode));
        ArgumentException.ThrowIfNullOrWhiteSpace(teamName);
        var document = DepthChartSourceIdentity.Load(html, sourceUrl, seasonEndYear,
            $"/teams/{brefCode}/{seasonEndYear}_depth.html", $"{DepthChartSourceIdentity.SeasonLabel(seasonEndYear)} {teamName} Depth Chart");
        var containers = document.DocumentNode.SelectNodes("//div[@id='div_depth_chart']");
        if (containers?.Count != 1) throw new InvalidDataException("The source does not contain one complete depth-chart section.");
        var boxes = containers[0].SelectNodes(".//div[starts-with(@id,'depth_chart_')]");
        if (boxes?.Count != Positions.Length || boxes.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != Positions.Length)
            throw new InvalidDataException("The depth chart must contain all five distinct position groups.");
        var entries = new List<ParsedDepthChartEntry>();
        var warnings = new List<DepthChartWarning>();
        for (var index = 0; index < Positions.Length; index++)
        {
            var position = Positions[index];
            var group = boxes.SingleOrDefault(x => x.Id == $"depth_chart_{index + 1}")
                ?? throw new InvalidDataException("The depth chart contains a missing or duplicate position identity.");
            var tables = group.SelectNodes("./table");
            if (tables?.Count != 1 || HtmlSourceDocument.Text(tables[0].SelectSingleNode("./caption")) != position.Caption)
                throw new InvalidDataException("The depth-chart position caption is missing or unrecognized.");
            var cells = tables[0].SelectNodes("./tr/td | ./tbody/tr/td");
            if (cells?.Count != 1) throw new InvalidDataException("The depth-chart position has an unrecognized cell layout.");
            var identities = new HashSet<string>(StringComparer.Ordinal);
            HtmlNode? player = null;
            short order = 0;
            foreach (var node in cells[0].ChildNodes)
            {
                if (node.NodeType == HtmlNodeType.Comment || node.Name == "br" || (node.NodeType == HtmlNodeType.Text && HtmlSourceDocument.Text(node).Length == 0)) continue;
                if (node.Name == "a" && player is null) { player = node; continue; }
                if (node.Name != "span" || player is null) throw new InvalidDataException("The depth-chart player/statistic pairing is unrecognized.");
                if (!Uri.TryCreate(sourceUrl, HtmlEntity.DeEntitize(player.GetAttributeValue("href", "")), out var playerUrl)
                    || !ScheduleHtmlParser.IsAllowedSourceUrl(playerUrl) || playerUrl.Query.Length != 0 || playerUrl.Fragment.Length != 0)
                    throw new InvalidDataException("The depth chart contains an invalid player link.");
                var identity = PlayerPath().Match(playerUrl.AbsolutePath);
                var name = HtmlSourceDocument.Text(player);
                if (!identity.Success || name.Length == 0 || identity.Groups["directory"].Value != identity.Groups["id"].Value[..1]
                    || !identities.Add(identity.Groups["id"].Value))
                    throw new InvalidDataException("The depth chart has an invalid or duplicate player identity in one position.");
                var raw = HtmlSourceDocument.Text(node);
                var values = Statistics().Match(raw);
                if (!values.Success) throw new InvalidDataException("The depth-chart statistics do not match the supported source layout.");
                order = checked((short)(order + 1));
                decimal? Read(string key, string field, bool signed = false)
                {
                    var token = values.Groups[key].Value;
                    if (token is "" or "-" or "—" or "N/A") return null;
                    if (!decimal.TryParse(token, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)
                        || value is < -999999999.999m or > 999999999.999m || decimal.Round(value, 3) != value || (!signed && value < 0))
                    {
                        warnings.Add(new DepthChartWarning(position.Code, order, field, token, "Invalid source number for this field; original value retained."));
                        return null;
                    }
                    return value;
                }
                entries.Add(new ParsedDepthChartEntry(identity.Groups["id"].Value, name, position.Code, order, position.Caption,
                    Read("mp", "minutesPlayed"), Read("pts", "pointsPerGame"), Read("reb", "reboundsPerGame"),
                    Read("ast", "assistsPerGame"), Read("ws", "winShares", true), raw));
                player = null;
            }
            if (player is not null) throw new InvalidDataException("A depth-chart player is missing the source statistic span.");
        }
        var canonical = entries.Select(x => new
        {
            x.PlayerBrefId, x.PositionCode, x.SourceOrder,
            Mp = Number(x.MinutesPlayed), Pts = Number(x.PointsPerGame), Reb = Number(x.ReboundsPerGame),
            Ast = Number(x.AssistsPerGame), Ws = Number(x.WinShares)
        }).ToArray();
        return new ParsedDepthChart(entries, warnings, DepthChartSourceIdentity.Hash(new
        { seasonEndYear, brefCode, Kind = "season_summary", Entries = canonical, Warnings = warnings }));
    }

    private static string? Number(decimal? value) => value?.ToString("0.###", CultureInfo.InvariantCulture);
    [GeneratedRegex(@"^/players/(?<directory>[a-z])/(?<id>[a-z][a-z0-9]*\d{2})\.html$")]
    private static partial Regex PlayerPath();
    [GeneratedRegex(@"^(?<mp>\S*) MP,\s*(?<pts>\S*) Pts/(?<reb>\S*) Reb/(?<ast>\S*) Ast,\s*(?<ws>\S*) WS$")]
    private static partial Regex Statistics();
}

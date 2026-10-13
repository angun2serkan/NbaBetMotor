using System.Globalization;
using System.Text.RegularExpressions;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.Scraping.Parsing;

/// <summary>Reads stable player identity and optional profile attributes; season statistics come from imported box scores.</summary>
public sealed partial class PlayerProfileHtmlParser : IPlayerProfileHtmlParser
{
    public Player Parse(string html, Uri sourceUrl)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        ScheduleHtmlParser.ValidateSourceUrl(sourceUrl);
        var identity = PlayerPath().Match(sourceUrl.AbsolutePath);
        if (!identity.Success || identity.Groups["letter"].Value[0] != identity.Groups["id"].Value[0])
            throw new ArgumentException("The profile URL must identify a Basketball Reference player.", nameof(sourceUrl));
        var document = HtmlSourceDocument.Load(html);
        var meta = document.DocumentNode.SelectSingleNode("//*[@id='meta']")
            ?? throw new InvalidDataException("The player source does not contain profile metadata.");
        var name = HtmlSourceDocument.Text(meta.SelectSingleNode(".//h1/span") ?? meta.SelectSingleNode(".//h1"));
        if (name.Length == 0) throw new InvalidDataException("The player source is missing its display name.");
        var text = HtmlSourceDocument.Text(meta);
        var height = ReadMetric(HeightCm().Match(text));
        var weight = ReadMetric(WeightKg().Match(text));
        if (height is null)
        {
            var imperial = ImperialHeight().Match(HtmlSourceDocument.Text(meta.SelectSingleNode(".//*[@itemprop='height']")));
            if (imperial.Success)
                height = decimal.Round((int.Parse(imperial.Groups["feet"].Value, CultureInfo.InvariantCulture) * 12
                    + int.Parse(imperial.Groups["inches"].Value, CultureInfo.InvariantCulture)) * 2.54m, 2);
        }
        if (weight is null)
        {
            var pounds = ReadMetric(WeightLb().Match(HtmlSourceDocument.Text(meta.SelectSingleNode(".//*[@itemprop='weight']"))));
            if (pounds is not null) weight = decimal.Round(pounds.Value * 0.45359237m, 2);
        }
        var birthKey = meta.SelectSingleNode(".//*[@data-birth]")?.GetAttributeValue("data-birth", "");
        DateOnly? birth = DateOnly.TryParseExact(birthKey, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsedBirth) ? parsedBirth : null;
        var shooting = ShootingHand().Match(text);
        var shoots = shooting.Success ? shooting.Groups["hand"].Value.ToLowerInvariant() switch
        {
            "right" => ShootingHands.Right,
            "left" => ShootingHands.Left,
            _ => ShootingHands.Unknown
        } : null;

        return new Player
        {
            BrefPlayerId = identity.Groups["id"].Value,
            FullName = name,
            BirthDate = birth,
            HeightCm = height,
            ListedWeightKg = weight,
            Shoots = shoots,
            SourceUrl = sourceUrl.AbsoluteUri
        };
    }

    private static decimal? ReadMetric(Match match) => match.Success
        && decimal.TryParse(match.Groups["value"].Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
        && value > 0 ? value : null;
    [GeneratedRegex(@"^/players/(?<letter>[a-z])/(?<id>[a-z][a-z0-9]+)\.html$")]
    private static partial Regex PlayerPath();
    [GeneratedRegex(@"(?<!\d)(?<value>\d+(?:\.\d+)?)\s*cm\b", RegexOptions.IgnoreCase)]
    private static partial Regex HeightCm();
    [GeneratedRegex(@"(?<!\d)(?<value>\d+(?:\.\d+)?)\s*kg\b", RegexOptions.IgnoreCase)]
    private static partial Regex WeightKg();
    [GeneratedRegex(@"(?<!\d)(?<value>\d+(?:\.\d+)?)\s*lb\b", RegexOptions.IgnoreCase)]
    private static partial Regex WeightLb();
    [GeneratedRegex(@"^(?<feet>[3-8])-(?<inches>[0-9]|1[01])$")]
    private static partial Regex ImperialHeight();
    [GeneratedRegex(@"\bShoots:\s*(?<hand>Right|Left|Unknown)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ShootingHand();
}

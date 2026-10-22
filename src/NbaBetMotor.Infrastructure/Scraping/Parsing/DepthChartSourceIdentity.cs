using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HtmlAgilityPack;

namespace NbaBetMotor.Infrastructure.Scraping.Parsing;

internal static class DepthChartSourceIdentity
{
    public static HtmlDocument Load(string html, Uri sourceUrl, short year, string path, string heading)
    {
        ScheduleHtmlParser.ValidateSourceUrl(sourceUrl);
        if (year < 1947 || sourceUrl.AbsolutePath != path)
            throw new ArgumentException("The source URL does not identify the requested season and dataset.", nameof(sourceUrl));
        var document = HtmlSourceDocument.Load(html);
        foreach (var comment in document.DocumentNode.SelectNodes("//comment()")?.ToArray() ?? [])
        {
            if (!comment.OuterHtml.Contains("div_depth_chart", StringComparison.Ordinal)) continue;
            var fragment = new HtmlDocument();
            fragment.LoadHtml(comment.OuterHtml[4..^3]);
            foreach (var chart in fragment.DocumentNode.SelectNodes("//div[@id='div_depth_chart']")?.ToArray() ?? [])
                comment.ParentNode.InsertBefore(chart.CloneNode(true), comment);
        }
        var canonicals = document.DocumentNode.SelectNodes("//link[@rel='canonical']");
        if (canonicals?.Count != 1 || !Uri.TryCreate(canonicals[0].GetAttributeValue("href", ""), UriKind.Absolute, out var canonical)
            || !ScheduleHtmlParser.IsAllowedSourceUrl(canonical) || canonical.AbsolutePath != path
            || canonical.Query.Length != 0 || canonical.Fragment.Length != 0)
            throw new InvalidDataException("The source canonical identity does not match the requested page.");
        var headings = document.DocumentNode.SelectNodes("//h1");
        if (headings?.Count != 1 || !string.Equals(HtmlSourceDocument.Text(headings[0]), heading, StringComparison.Ordinal))
            throw new InvalidDataException("The source heading does not match the requested season and team.");
        return document;
    }

    public static string SeasonLabel(short year) => $"{year - 1}-{(year % 100).ToString("D2", CultureInfo.InvariantCulture)}";
    public static string Hash<T>(T content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(content)))).ToLowerInvariant();
}

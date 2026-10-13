using System.Text.RegularExpressions;
using HtmlAgilityPack;
namespace NbaBetMotor.Infrastructure.Scraping.Parsing;
/// <summary>Reads the source DOM, including tables hidden inside source HTML comments.</summary>
public static partial class HtmlSourceDocument
{
    public static HtmlDocument Load(string html)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(html);
        var document = new HtmlDocument();
        document.LoadHtml(html);
        var comments = document.DocumentNode.SelectNodes("//comment()");
        if (comments is not null)
        {
            foreach (var comment in comments.ToArray())
            {
                var text = comment.OuterHtml;
                if (!text.Contains("<table", StringComparison.OrdinalIgnoreCase)) continue;
                var body = text.StartsWith("<!--", StringComparison.Ordinal) ? text[4..] : text;
                if (body.EndsWith("-->", StringComparison.Ordinal)) body = body[..^3];
                var fragment = new HtmlDocument();
                fragment.LoadHtml(body);
                var tables = fragment.DocumentNode.SelectNodes("//table");
                if (tables is null) continue;
                foreach (var table in tables)
                    comment.ParentNode.InsertBefore(table.CloneNode(true), comment);
            }
        }
        var ids = document.DocumentNode.SelectNodes("//table[@id]");
        if (ids is not null && ids.GroupBy(node => node.GetAttributeValue("id", ""), StringComparer.Ordinal).Any(group => group.Count() > 1))
            throw new InvalidDataException("The source contains duplicate table identities.");
        return document;
    }
    public static string Text(HtmlNode? node) => node is null ? "" :
        Whitespace().Replace(HtmlEntity.DeEntitize(node.InnerText).Replace('\u00a0', ' '), " ").Trim();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}

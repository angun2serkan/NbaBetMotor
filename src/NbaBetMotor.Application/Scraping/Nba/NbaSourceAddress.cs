using System.Text.RegularExpressions;

namespace NbaBetMotor.Application.Scraping.Nba;

public static partial class NbaSourceAddress
{
    public static Uri Parse(string? value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !string.Equals(uri.Host, "www.nba.com", StringComparison.OrdinalIgnoreCase) ||
            uri.Port != 443 || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !GamePath().IsMatch(uri.AbsolutePath))
            throw new ArgumentException("NBA için bu maça ait https://www.nba.com/game/... adresini girin.");
        return uri;
    }

    public static string GameId(Uri uri) => GamePath().Match(Parse(uri.AbsoluteUri).AbsolutePath).Groups[1].Value;

    [GeneratedRegex(@"\A/game/(?:[a-z0-9]+(?:-[a-z0-9]+)*-)?(002[0-9]{7})(?:/box-score)?/?\z", RegexOptions.CultureInvariant)]
    private static partial Regex GamePath();
}

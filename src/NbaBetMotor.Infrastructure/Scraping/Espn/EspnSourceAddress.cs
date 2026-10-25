using System.Text.RegularExpressions;

namespace NbaBetMotor.Infrastructure.Scraping.Espn;

public static partial class EspnSourceAddress
{
    public const short SupportedSeasonEndYear = 2027;
    public static readonly Uri CatalogSeed = new("https://www.espn.com/nba/team/depth/_/name/lal/los-angeles-lakers");

    public static string ValidateTeamDepthUrl(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps || url.Host != "www.espn.com" || url.Port != 443
            || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0)
            throw new ArgumentException("Only HTTPS ESPN NBA team depth-chart URLs are supported.", nameof(url));
        var match = TeamPath().Match(url.AbsolutePath);
        if (!match.Success) throw new ArgumentException("Unsupported ESPN NBA team depth-chart path.", nameof(url));
        return match.Groups["code"].Value;
    }

    public static void ValidateSeason(short seasonEndYear)
    {
        if (seasonEndYear != SupportedSeasonEndYear)
            throw new ArgumentException("ESPN depth charts are enabled only for the 2026–27 season.", nameof(seasonEndYear));
    }

    [GeneratedRegex(@"^/nba/team/depth/_/name/(?<code>[a-z]{2,4})(?:/[a-z0-9-]+)?/?$")]
    private static partial Regex TeamPath();
}

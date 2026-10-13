using System.Globalization;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.Scraping.Parsing;

/// <summary>
/// Reads league schedule candidates. Notes and separators exclude explicit postseason games,
/// but completed games still need authoritative box-score classification before importing.
/// A generic NBA Cup note is insufficient to identify the cup final.
/// </summary>
public sealed partial class ScheduleHtmlParser : IScheduleHtmlParser
{
    private static readonly TimeZoneInfo EasternTime = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
    private static readonly HashSet<string> Months = new(StringComparer.Ordinal)
    {
        "january", "february", "march", "april", "may", "june", "july", "august",
        "september", "october", "november", "december"
    };

    public ParsedSchedulePage Parse(string html, Uri sourceUrl, short seasonEndYear)
    {
        ArgumentNullException.ThrowIfNull(sourceUrl);
        ValidateSourceUrl(sourceUrl);
        if (seasonEndYear < 1947 || !IsSchedulePath(sourceUrl.AbsolutePath, seasonEndYear, allowBasePage: true))
            throw new ArgumentException("The schedule URL must identify the requested NBA season.", nameof(sourceUrl));

        var document = HtmlSourceDocument.Load(html);
        var table = document.DocumentNode.SelectSingleNode("//table[@id='schedule']")
            ?? throw new InvalidDataException("The source does not contain the NBA schedule table.");
        var games = new List<ParsedScheduleGame>();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        var monthUrls = ReadMonthUrls(document, sourceUrl, seasonEndYear);
        string? sectionType = null;
        DateOnly? firstPostseasonDate = null;
        DateOnly? regularSeasonEndDate = null;
        DateOnly? lastRegularDate = null;

        foreach (var row in table.SelectNodes("./tbody/tr | ./tr")?.ToArray() ?? [])
        {
            if (row.GetAttributeValue("class", "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("thead", StringComparer.Ordinal))
            {
                var header = HtmlSourceDocument.Text(row);
                if (header.Contains("End of Regular Season", StringComparison.OrdinalIgnoreCase)) regularSeasonEndDate = lastRegularDate;
                var headerType = ExplicitGameType(header);
                if (headerType is GameTypes.Playoffs or GameTypes.PlayIn or GameTypes.Preseason) sectionType = headerType;
                if (header.Equals("Regular Season", StringComparison.OrdinalIgnoreCase)) sectionType = GameTypes.RegularSeason;
                continue;
            }
            var dateCell = Cell(row, "date_game");
            var awayCell = Cell(row, "visitor_team_name");
            var homeCell = Cell(row, "home_team_name");
            if (awayCell is null && homeCell is null)
            {
                var text = HtmlSourceDocument.Text(row);
                if (text.Contains("End of Regular Season", StringComparison.OrdinalIgnoreCase))
                    regularSeasonEndDate = lastRegularDate;
                var markerType = ExplicitGameType(text);
                if (markerType is GameTypes.Playoffs or GameTypes.PlayIn or GameTypes.Preseason)
                    sectionType = markerType;
                if (text.Equals("Regular Season", StringComparison.OrdinalIgnoreCase)) sectionType = GameTypes.RegularSeason;
                continue;
            }

            var date = ReadDate(dateCell, seasonEndYear);
            var away = ReadTeam(awayCell, sourceUrl, seasonEndYear);
            var home = ReadTeam(homeCell, sourceUrl, seasonEndYear);
            if (away.BrefCode == home.BrefCode)
                throw new InvalidDataException("A schedule game cannot contain the same team twice.");
            var notes = OptionalText(Cell(row, "game_remarks"));
            var type = ExplicitGameType(notes ?? "") ?? sectionType ?? GameTypes.RegularSeason;
            if (type is GameTypes.PlayIn or GameTypes.Playoffs)
                firstPostseasonDate = firstPostseasonDate is null || date < firstPostseasonDate ? date : firstPostseasonDate;
            if (type == GameTypes.RegularSeason)
                lastRegularDate = lastRegularDate is null || date > lastRegularDate ? date : lastRegularDate;

            var awayScore = ReadNonNegativeInt(Cell(row, "visitor_pts"), "visitor points");
            var homeScore = ReadNonNegativeInt(Cell(row, "home_pts"), "home points");
            var boxLink = Cell(row, "box_score_text")?.SelectSingleNode(".//a[@href]");
            Uri? boxUrl = null;
            string? brefGameId = null;
            if (boxLink is not null)
            {
                boxUrl = ResolveSourceUrl(sourceUrl, boxLink.GetAttributeValue("href", ""));
                var match = BoxScorePath().Match(boxUrl.AbsolutePath);
                if (!match.Success || !DateOnly.TryParseExact(match.Groups["date"].Value, "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var identityDate) || identityDate != date)
                    throw new InvalidDataException("The schedule box-score link has an invalid game identity or date.");
                brefGameId = match.Groups["id"].Value;
                if (match.Groups["team"].Value != home.BrefCode)
                    throw new InvalidDataException("The box-score identity does not match the designated home team.");
            }

            var status = ReadStatus(notes, boxUrl, awayScore, homeScore);
            var startText = OptionalText(Cell(row, "game_start_time"));
            var game = new Game
            {
                BrefGameId = brefGameId,
                SourceUrl = boxUrl?.AbsoluteUri,
                GameDate = date,
                SourceStartTimeText = startText,
                SourceStartTimezone = startText is null ? null : "America/New_York",
                ScheduledStartAt = ReadEasternStart(date, startText),
                Status = status,
                GameType = type,
                CountsTowardRegularSeason = type == GameTypes.RegularSeason,
                NeutralSite = HtmlSourceDocument.Text(Cell(row, "game_location")).Equals("N", StringComparison.OrdinalIgnoreCase)
                    || (notes?.Contains("Neutral Site", StringComparison.OrdinalIgnoreCase) ?? false),
                Attendance = ReadNonNegativeInt(Cell(row, "attendance"), "attendance"),
                ElapsedSeconds = ReadDuration(Cell(row, "game_duration")),
                OvertimeCount = ReadOvertimes(Cell(row, "overtimes"), status),
                Notes = notes
            };
            var identity = brefGameId ?? $"{date:yyyy-MM-dd}:{away.BrefCode}:{home.BrefCode}";
            if (!identities.Add(identity))
                throw new InvalidDataException("The schedule contains a duplicate game identity.");
            games.Add(new ParsedScheduleGame(game, away, home, awayScore, homeScore,
                OptionalText(Cell(row, "arena_name"))));
        }

        return new ParsedSchedulePage(games, monthUrls, regularSeasonEndDate, firstPostseasonDate);
    }

    private static IReadOnlyList<Uri> ReadMonthUrls(HtmlDocument document, Uri sourceUrl, short seasonEndYear)
    {
        var result = new List<Uri>();
        var identities = new HashSet<string>(StringComparer.Ordinal);
        foreach (var link in document.DocumentNode.SelectNodes("//a[@href]")?.ToArray() ?? [])
        {
            if (!Uri.TryCreate(sourceUrl, HtmlEntity.DeEntitize(link.GetAttributeValue("href", "")), out var url)
                || !IsAllowedSourceUrl(url) || !IsSchedulePath(url.AbsolutePath, seasonEndYear, allowBasePage: false)
                || url.Query.Length != 0 || url.Fragment.Length != 0) continue;
            if (identities.Add(url.AbsolutePath)) result.Add(url);
        }
        return result;
    }

    private static bool IsSchedulePath(string path, short year, bool allowBasePage)
    {
        var prefix = $"/leagues/NBA_{year}_games";
        if (allowBasePage && path == prefix + ".html") return true;
        return path.StartsWith(prefix + "-", StringComparison.Ordinal) && path.EndsWith(".html", StringComparison.Ordinal)
            && Months.Contains(path[(prefix.Length + 1)..^5]);
    }

    internal static bool IsAllowedSourceUrl(Uri url) => url.IsAbsoluteUri && url.Scheme == Uri.UriSchemeHttps
        && url.Port == 443 && url.UserInfo.Length == 0
        && (url.Host.Equals("www.basketball-reference.com", StringComparison.OrdinalIgnoreCase)
            || url.Host.Equals("basketball-reference.com", StringComparison.OrdinalIgnoreCase));

    internal static void ValidateSourceUrl(Uri url)
    {
        if (!IsAllowedSourceUrl(url) || url.Query.Length != 0 || url.Fragment.Length != 0)
            throw new ArgumentException("The parser source URL must be a canonical Basketball Reference HTTPS URL.", nameof(url));
    }

    private static Uri ResolveSourceUrl(Uri sourceUrl, string href)
    {
        if (!Uri.TryCreate(sourceUrl, HtmlEntity.DeEntitize(href), out var url))
            throw new InvalidDataException("The source contains an invalid link.");
        if (!IsAllowedSourceUrl(url) || url.Query.Length != 0 || url.Fragment.Length != 0)
            throw new InvalidDataException("The source contains a link outside canonical Basketball Reference pages.");
        return url;
    }

    private static ParsedTeam ReadTeam(HtmlNode? cell, Uri sourceUrl, short seasonEndYear)
    {
        var link = cell?.SelectSingleNode(".//a[@href]")
            ?? throw new InvalidDataException("A schedule row is missing a team identity.");
        var url = ResolveSourceUrl(sourceUrl, link.GetAttributeValue("href", ""));
        var match = TeamPath().Match(url.AbsolutePath);
        if (!match.Success || match.Groups["year"].Value != seasonEndYear.ToString(CultureInfo.InvariantCulture))
            throw new InvalidDataException("A schedule team link does not identify the requested NBA season.");
        var name = HtmlSourceDocument.Text(link);
        if (name.Length == 0) throw new InvalidDataException("A schedule team is missing its display name.");
        return new ParsedTeam(match.Groups["team"].Value, name, url.AbsoluteUri);
    }

    private static DateOnly ReadDate(HtmlNode? cell, short seasonEndYear)
    {
        if (cell is null) throw new InvalidDataException("A schedule row is missing its source date.");
        var key = cell.GetAttributeValue("csk", "");
        var valid = DateOnly.TryParseExact(key, ["yyyy-MM-dd", "yyyyMMdd"], CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date)
            || DateOnly.TryParseExact(HtmlSourceDocument.Text(cell), ["ddd, MMM d, yyyy", "ddd, MMM dd, yyyy", "MMM d, yyyy", "yyyy-MM-dd"],
                CultureInfo.GetCultureInfo("en-US"), DateTimeStyles.None, out date);
        if (!valid || date.Year < seasonEndYear - 1 || date.Year > seasonEndYear)
            throw new InvalidDataException("A schedule row has an invalid date for the requested season.");
        return date;
    }

    private static string? ExplicitGameType(string text)
    {
        if (text.Contains("Preseason", StringComparison.OrdinalIgnoreCase)) return GameTypes.Preseason;
        if (text.Contains("Play-In", StringComparison.OrdinalIgnoreCase) || text.Contains("Play In", StringComparison.OrdinalIgnoreCase))
            return GameTypes.PlayIn;
        if ((text.Contains("NBA Cup", StringComparison.OrdinalIgnoreCase) || text.Contains("In-Season Tournament", StringComparison.OrdinalIgnoreCase))
            && CupFinal().IsMatch(text))
            return GameTypes.NbaCupFinal;
        if (text.Contains("Playoffs", StringComparison.OrdinalIgnoreCase) || text.Contains("First Round", StringComparison.OrdinalIgnoreCase)
            || text.Contains("Conference Final", StringComparison.OrdinalIgnoreCase) || text.Contains("Conference Semifinal", StringComparison.OrdinalIgnoreCase)
            || text.Contains("NBA Finals", StringComparison.OrdinalIgnoreCase)) return GameTypes.Playoffs;
        return null;
    }

    private static string ReadStatus(string? notes, Uri? boxUrl, int? awayScore, int? homeScore)
    {
        if (notes?.Contains("Postponed", StringComparison.OrdinalIgnoreCase) == true) return GameStatuses.Postponed;
        if (notes?.Contains("Cancelled", StringComparison.OrdinalIgnoreCase) == true
            || notes?.Contains("Canceled", StringComparison.OrdinalIgnoreCase) == true) return GameStatuses.Cancelled;
        if (boxUrl is not null && awayScore is not null && homeScore is not null && awayScore != homeScore) return GameStatuses.Final;
        return awayScore is not null || homeScore is not null ? GameStatuses.InProgress : GameStatuses.Scheduled;
    }

    private static DateTimeOffset? ReadEasternStart(DateOnly date, string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Equals("TBD", StringComparison.OrdinalIgnoreCase)
            || text.Equals("TBA", StringComparison.OrdinalIgnoreCase)) return null;
        var match = StartTime().Match(text);
        if (!match.Success) throw new InvalidDataException("A schedule start time is not recognizable.");
        var hour = int.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture);
        var minute = int.Parse(match.Groups["minute"].Value, CultureInfo.InvariantCulture);
        if (hour is < 1 or > 12 || minute > 59) throw new InvalidDataException("A schedule start time is out of range.");
        hour = hour % 12 + (match.Groups["meridian"].Value.StartsWith("p", StringComparison.OrdinalIgnoreCase) ? 12 : 0);
        var local = date.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Unspecified);
        if (EasternTime.IsInvalidTime(local) || EasternTime.IsAmbiguousTime(local))
            throw new InvalidDataException("A schedule start time is ambiguous or invalid in Eastern time.");
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(local, EasternTime), TimeSpan.Zero);
    }

    private static int? ReadNonNegativeInt(HtmlNode? cell, string field)
    {
        var text = HtmlSourceDocument.Text(cell);
        if (text.Length == 0) return null;
        if (!int.TryParse(text, NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out var value) || value < 0)
            throw new InvalidDataException($"The schedule {field} value is invalid.");
        return value;
    }

    private static int? ReadOvertimes(HtmlNode? cell, string status)
    {
        var text = HtmlSourceDocument.Text(cell);
        if (text.Length == 0) return status == GameStatuses.Final ? 0 : null;
        var match = Overtimes().Match(text);
        if (!match.Success) throw new InvalidDataException("The schedule overtime count is invalid.");
        return match.Groups["count"].Value.Length == 0 ? 1 : int.Parse(match.Groups["count"].Value, CultureInfo.InvariantCulture);
    }

    private static int? ReadDuration(HtmlNode? cell)
    {
        var text = HtmlSourceDocument.Text(cell);
        if (text.Length == 0) return null;
        var parts = text.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var hours)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes > 59 || hours > 23)
            throw new InvalidDataException("The schedule elapsed game duration is invalid.");
        return hours * 3600 + minutes * 60;
    }

    private static HtmlNode? Cell(HtmlNode row, string name) => row.SelectSingleNode($"./th[@data-stat='{name}'] | ./td[@data-stat='{name}']");
    private static string? OptionalText(HtmlNode? node) => HtmlSourceDocument.Text(node) is { Length: > 0 } value ? value : null;
    [GeneratedRegex(@"^/teams/(?<team>[A-Z]{3})/(?<year>\d{4})\.html$")]
    private static partial Regex TeamPath();
    [GeneratedRegex(@"^/boxscores/(?<id>(?<date>\d{8})\d(?<team>[A-Z]{3}))\.html$")]
    private static partial Regex BoxScorePath();
    [GeneratedRegex(@"^(?<hour>\d{1,2}):(?<minute>\d{2})\s*(?<meridian>[ap](?:m)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex StartTime();
    [GeneratedRegex(@"^(?<count>[1-9]\d*)?OT$", RegexOptions.IgnoreCase)]
    private static partial Regex Overtimes();
    [GeneratedRegex(@"\b(?:Final|Championship)\b", RegexOptions.IgnoreCase)]
    private static partial Regex CupFinal();
}

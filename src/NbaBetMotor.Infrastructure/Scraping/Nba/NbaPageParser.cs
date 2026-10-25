using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using HtmlAgilityPack;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Domain.Constants;

namespace NbaBetMotor.Infrastructure.Scraping.Nba;

/// <summary>Reads the observed NBA.com Next.js game payload, not the unverified CDN schema.</summary>
public sealed class NbaPageParser : INbaPageParser
{
    public const string ParserVersion = "nba-next-game-v1";
    private static readonly Regex GameIdPattern = new(@"\A[0-9]{10}\z", RegexOptions.CultureInvariant);
    private static readonly (string Target, string Source)[] Counts =
    [
        ("fgm", "fieldGoalsMade"), ("fga", "fieldGoalsAttempted"),
        ("fg3m", "threePointersMade"), ("fg3a", "threePointersAttempted"),
        ("ftm", "freeThrowsMade"), ("fta", "freeThrowsAttempted"),
        ("orb", "reboundsOffensive"), ("drb", "reboundsDefensive"), ("trb", "reboundsTotal"),
        ("ast", "assists"), ("stl", "steals"), ("blk", "blocks"), ("tov", "turnovers"),
        ("pf", "foulsPersonal"), ("pts", "points"), ("plusMinus", "plusMinusPoints")
    ];

    public ParsedNbaGame Parse(string html, Uri sourceUrl, string expectedSourceGameId, short expectedSeasonEndYear)
    {
        ArgumentNullException.ThrowIfNull(html);
        ValidatePageUrl(sourceUrl, expectedSourceGameId);
        if (expectedSeasonEndYear is < 1947 or > 9999) throw Invalid("The requested NBA season is invalid.");
        if (html.Length == 0 || html.Length > NbaClient.MaxBodyBytes) throw Invalid("The NBA page is empty or exceeds the size limit.");
        var json = html.TrimStart();
        if (!json.StartsWith('{'))
        {
            var document = new HtmlDocument();
            document.LoadHtml(html);
            var scripts = document.DocumentNode.SelectNodes("//script[@id='__NEXT_DATA__']");
            if (scripts is null || scripts.Count != 1) throw Invalid("The NBA page must contain exactly one __NEXT_DATA__ script.");
            if (!string.Equals(scripts[0].GetAttributeValue("type", ""), "application/json", StringComparison.OrdinalIgnoreCase))
                throw Invalid("The NBA game script is not application/json.");
            json = scripts[0].InnerText;
        }
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
            EnsureUniqueProperties(document.RootElement);
            var props = Object(Object(document.RootElement, "props"), "pageProps");
            var analytics = Object(props, "analyticsObject");
            var game = Object(props, "game");
            if (Text(analytics, "seasonType") != "Regular Season" || Integer(analytics, "season") != expectedSeasonEndYear - 1)
                throw Invalid("The NBA page does not establish the requested regular season.");
            var sourceGameId = Text(game, "gameId");
            if (sourceGameId != expectedSourceGameId || Text(analytics, "gameID") != expectedSourceGameId)
                throw Invalid("The NBA game identity does not match the requested game.");
            if (Integer(game, "gameStatus") != 3) throw Invalid("Only final NBA games can be parsed.");
            var finalPeriod = Integer(game, "period");
            if (finalPeriod is < 4 or > short.MaxValue) throw Invalid("The final NBA period is invalid.");
            var warnings = new List<ParsedNbaWarning>();
            var playerIds = new HashSet<string>(StringComparer.Ordinal);
            var away = ReadTeam(Object(game, "awayTeam"), finalPeriod, warnings, playerIds);
            var home = ReadTeam(Object(game, "homeTeam"), finalPeriod, warnings, playerIds);
            if (away.SourceTeamId == home.SourceTeamId || away.Tricode == home.Tricode || away.Score == home.Score)
                throw Invalid("The final NBA game needs two distinct teams and cannot be tied.");
            if (Identity(game, "awayTeamId") != away.SourceTeamId || Identity(game, "homeTeamId") != home.SourceTeamId)
                throw Invalid("The NBA home/away team identities are inconsistent.");
            var code = Text(game, "gameCode");
            if (code.Length != 15 || code[8] != '/' || code[9..] != away.Tricode + home.Tricode ||
                !DateOnly.TryParseExact(code[..8], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                throw Invalid("The NBA game code does not match the game date and home/away teams.");
            if (date.Year != expectedSeasonEndYear - 1 && date.Year != expectedSeasonEndYear)
                throw Invalid("The NBA game date is outside the requested season years.");
            var utcText = Text(game, "gameTimeUTC");
            if (!DateTimeOffset.TryParse(utcText, CultureInfo.InvariantCulture, DateTimeStyles.None, out var start) ||
                !Regex.IsMatch(utcText, @"(?:Z|\+00:00)\z", RegexOptions.CultureInvariant) || start.Offset != TimeSpan.Zero ||
                Math.Abs(DateOnly.FromDateTime(start.UtcDateTime).DayNumber - date.DayNumber) > 1)
                throw Invalid("The NBA scheduled start must be an explicit UTC timestamp near the game date.");
            var attendance = OptionalInteger(game, "attendance");
            if (attendance < 0) throw Invalid("The NBA attendance is invalid.");
            int? elapsed = null;
            if (game.TryGetProperty("duration", out var duration) && duration.ValueKind != JsonValueKind.Null)
            {
                var value = StringValue(duration, "duration");
                if (value.Length > 0) elapsed = ClockSeconds(value, hours: true);
            }
            return new ParsedNbaGame(sourceGameId, expectedSeasonEndYear, date, start, GameTypes.RegularSeason,
                finalPeriod - 4, attendance, elapsed, away, home, warnings)
            {
                NeutralSite = game.TryGetProperty("isNeutral", out var neutral) && neutral.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? neutral.GetBoolean() : throw Invalid("The NBA neutral-site indicator is missing or malformed.")
            };
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("The NBA Next.js payload is malformed JSON.", exception);
        }
    }

    public static void ValidatePageUrl(Uri url, string? expectedSourceGameId = null)
    {
        ArgumentNullException.ThrowIfNull(url);
        var parsed = NbaSourceAddress.Parse(url.OriginalString);
        if (expectedSourceGameId is not null && (!GameIdPattern.IsMatch(expectedSourceGameId) || NbaSourceAddress.GameId(parsed) != expectedSourceGameId))
            throw new ArgumentException("Only the requested HTTPS www.nba.com game page or box-score page is allowed.", nameof(url));
    }

    private static ParsedNbaTeam ReadTeam(JsonElement team, int finalPeriod, List<ParsedNbaWarning> warnings, HashSet<string> gamePlayerIds)
    {
        var id = Identity(team, "teamId");
        var tricode = Text(team, "teamTricode");
        if (!Regex.IsMatch(tricode, @"\A[A-Z]{3}\z", RegexOptions.CultureInvariant)) throw Invalid("The NBA team tricode is invalid.");
        var city = Text(team, "teamCity");
        var name = Text(team, "teamName");
        if (city.Length == 0 || name.Length == 0) throw Invalid("The NBA team name is missing.");
        var score = Integer(team, "score");
        if (score < 0) throw Invalid("The NBA final score is invalid.");
        var periods = new List<ParsedNbaPeriod>();
        foreach (var period in Array(team, "periods"))
        {
            var number = Integer(period, "period");
            var points = Integer(period, "score");
            if (number < 1 || number > finalPeriod || points < 0 || (number <= 4 && Text(period, "periodType") != "REGULAR"))
                throw Invalid("The NBA period line score is invalid.");
            periods.Add(new ParsedNbaPeriod((short)number, points));
        }
        if (periods.Count != finalPeriod || !periods.Select(value => (int)value.Period).Order().SequenceEqual(Enumerable.Range(1, finalPeriod)) ||
            periods.Sum(value => (long)value.Score) != score)
            throw Invalid("The NBA periods must be contiguous and sum to the final score.");
        var players = new List<ParsedNbaPlayer>();
        foreach (var player in Array(team, "players"))
        {
            if (players.Count >= 100) throw Invalid("The NBA team roster exceeds the supported size.");
            var playerId = Identity(player, "personId");
            if (!gamePlayerIds.Add(playerId)) throw Invalid("An NBA player identity appears more than once in the game.");
            var firstName = Text(player, "firstName");
            var familyName = Text(player, "familyName");
            if (firstName.Length == 0 && familyName.Length == 0) throw Invalid("The NBA player name is missing.");
            var position = Text(player, "position");
            var comment = Text(player, "comment");
            var stats = Object(player, "statistics");
            var minutes = Text(stats, "minutes");
            string status;
            NbaBasicStatistics? parsedStats;
            bool? starter;
            if (comment.Length == 0 && minutes.Length > 0)
            {
                status = ParticipationStatuses.Played;
                if (position is not ("" or "F" or "G" or "C")) throw Invalid("The NBA starting position is unsupported.");
                starter = position.Length > 0;
                parsedStats = ReadStatistics(stats, id, playerId, warnings);
            }
            else
            {
                status = comment.StartsWith("DNP - ", StringComparison.Ordinal) ? ParticipationStatuses.Dnp
                    : comment.StartsWith("Inactive - ", StringComparison.Ordinal) ? ParticipationStatuses.Inactive
                    : throw Invalid("The NBA player participation is not established by the observed schema.");
                if (minutes.Length != 0 || position.Length != 0 || Counts.Any(field => OptionalInteger(stats, field.Source) is { } value && value != 0))
                    throw Invalid("An NBA non-playing player has recorded playing time or statistics.");
                starter = null;
                parsedStats = null;
            }
            players.Add(new ParsedNbaPlayer(playerId, firstName, familyName, Text(player, "playerSlug"), position, comment, status, starter, parsedStats));
        }
        if (players.Count == 0 || players.Count(value => value.IsStarter == true) != 5)
            throw Invalid("The NBA roster must identify exactly five starters for each team.");
        return new ParsedNbaTeam(id, tricode, city, name, score, periods.OrderBy(value => value.Period).ToArray(), players,
            ReadStatistics(Object(team, "statistics"), id, null, warnings));
    }

    private static NbaBasicStatistics ReadStatistics(JsonElement stats, string teamId, string? playerId, List<ParsedNbaWarning> warnings)
    {
        var values = new Dictionary<string, int?>(StringComparer.Ordinal);
        var raw = new Dictionary<string, (string Source, string Value)>(StringComparer.Ordinal);
        foreach (var (target, source) in Counts)
        {
            values[target] = null;
            if (playerId is null && target == "plusMinus") continue; // Canonical team basics have no plus/minus field.
            if (!stats.TryGetProperty(source, out var value) || value.ValueKind == JsonValueKind.Null) continue;
            if (value.ValueKind != JsonValueKind.Number) throw Invalid($"The NBA statistic {source} is not numeric.");
            raw[target] = (source, value.GetRawText());
            if (!value.TryGetInt32(out var count))
            {
                if (value.TryGetDecimal(out var numeric) && decimal.Truncate(numeric) != numeric)
                    throw Invalid($"The NBA count {source} is not an integer.");
                Warn(target, "out_of_range");
            }
            else if (target != "plusMinus" && count < 0) Warn(target, "negative_value");
            else values[target] = count;
        }
        // The observed page uses player-summed turnovers; it omits team-only turnovers.
        // Preserve the source value as evidence without claiming it is total team TOV.
        if (playerId is null && raw.ContainsKey("tov") && values["tov"] is not null) Warn("tov", "team_total_turnovers_unverified");
        foreach (var (smaller, larger) in new[] { ("fgm", "fga"), ("fg3m", "fg3a"), ("ftm", "fta"), ("fg3m", "fgm"), ("fg3a", "fga") })
            if (values[smaller] is { } small && values[larger] is { } large && small > large)
            { Warn(smaller, "inconsistent_shooting_counts"); Warn(larger, "inconsistent_shooting_counts"); }
        if (values["fgm"] is { } made && values["fg3m"] is { } threes && values["fga"] is { } attempted && values["fg3a"] is { } attemptedThrees && made - threes > attempted - attemptedThrees)
            foreach (var key in new[] { "fgm", "fg3m", "fga", "fg3a" }) Warn(key, "inconsistent_shooting_counts");
        var minutes = Text(stats, "minutes");
        return new NbaBasicStatistics
        {
            SecondsPlayed = minutes.Length == 0 ? null : ClockSeconds(minutes, hours: false),
            Fgm = values["fgm"], Fga = values["fga"], Fg3m = values["fg3m"], Fg3a = values["fg3a"],
            Ftm = values["ftm"], Fta = values["fta"], Orb = values["orb"], Drb = values["drb"], Trb = values["trb"],
            Ast = values["ast"], Stl = values["stl"], Blk = values["blk"], Tov = values["tov"], Pf = values["pf"], Pts = values["pts"], PlusMinus = values["plusMinus"]
        };

        void Warn(string target, string reason)
        {
            values[target] = null;
            if (warnings.Any(value => value.SourceTeamId == teamId && value.SourcePlayerId == playerId && value.Statistic == target)) return;
            warnings.Add(new ParsedNbaWarning(teamId, playerId, target, raw[target].Source, raw[target].Value, reason));
        }
    }

    private static int ClockSeconds(string value, bool hours)
    {
        var match = Regex.Match(value, @"\A(?<major>[0-9]{1,7}):(?<minor>[0-5][0-9])\z", RegexOptions.CultureInvariant);
        if (!match.Success) throw Invalid("The NBA duration or minutes value is malformed.");
        var major = long.Parse(match.Groups["major"].Value, CultureInfo.InvariantCulture);
        var minor = int.Parse(match.Groups["minor"].Value, CultureInfo.InvariantCulture);
        var result = (major * 60 + minor) * (hours ? 60 : 1);
        if (result > int.MaxValue) throw Invalid("The NBA time value exceeds the supported range.");
        return (int)result;
    }

    private static JsonElement Object(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Object
            ? value : throw Invalid($"The NBA object {name} is missing or malformed.");
    private static JsonElement.ArrayEnumerator Array(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray() : throw Invalid($"The NBA array {name} is missing or malformed.");
    private static string Text(JsonElement parent, string name) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value)
        ? StringValue(value, name) : throw Invalid($"The NBA string {name} is missing.");
    private static string StringValue(JsonElement value, string name) => value.ValueKind == JsonValueKind.String
        ? value.GetString()! : throw Invalid($"The NBA string {name} is malformed.");
    private static int Integer(JsonElement parent, string name) => OptionalInteger(parent, name) ?? throw Invalid($"The NBA integer {name} is missing.");
    private static int? OptionalInteger(JsonElement parent, string name)
    {
        if (parent.ValueKind != JsonValueKind.Object) throw Invalid($"The NBA object containing {name} is malformed.");
        if (!parent.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null) return null;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var integer) ? integer : throw Invalid($"The NBA integer {name} is malformed.");
    }
    private static string Identity(JsonElement parent, string name)
    {
        if (parent.ValueKind != JsonValueKind.Object || !parent.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.Number || !value.TryGetInt64(out var id) || id <= 0)
            throw Invalid($"The NBA identity {name} is missing or malformed.");
        return id.ToString(CultureInfo.InvariantCulture);
    }
    private static void EnsureUniqueProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw Invalid("The NBA JSON contains duplicate object properties.");
                EnsureUniqueProperties(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var item in value.EnumerateArray()) EnsureUniqueProperties(item);
    }
    private static InvalidDataException Invalid(string message) => new(message);
}

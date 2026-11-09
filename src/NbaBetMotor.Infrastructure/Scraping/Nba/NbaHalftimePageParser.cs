using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using NbaBetMotor.Application.Halftime;

namespace NbaBetMotor.Infrastructure.Scraping.Nba;

public static class NbaHalftimePageParser
{
    private static readonly Regex GamePath = new(@"\A/game/(?:[a-z0-9]+(?:-[a-z0-9]+)*-)?([0-9]{10})/box-score/?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    internal static bool IsGamePage(string url, string gameId) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.Host == "www.nba.com" && uri.Port == 443
        && uri.UserInfo.Length == 0 && uri.Query.Length == 0 && uri.Fragment.Length == 0
        && GamePath.Match(uri.AbsolutePath).Groups[1].Value == gameId;

    public static NbaLiveGame Parse(string json, string nbaGameId, string sourceUrl, string? displayedStatus = null)
    {
        if (nbaGameId.Length != 10 || !nbaGameId.All(char.IsAsciiDigit) || !IsGamePage(sourceUrl, nbaGameId))
            throw new NbaLiveSourceException("identity", "NBA.com maç bağlantısı doğrulanamadı.");

        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
            var props = Get(Get(document.RootElement, "props"), "pageProps");
            var game = Get(props, "game");
            if (game.ValueKind != JsonValueKind.Object)
                throw new NbaLiveSourceException("box-score", "NBA.com Box Score maç verisi bulunamadı.");
            if (Text(game, "gameId") != nbaGameId)
                throw new NbaLiveSourceException("identity", "NBA.com Box Score farklı bir maç kimliği içeriyor.");

            var home = Get(game, "homeTeam");
            var away = Get(game, "awayTeam");
            var homeId = Id(home, "teamId");
            var awayId = Id(away, "teamId");
            var homeName = TeamName(home);
            var awayName = TeamName(away);
            if (homeId is null || awayId is null || homeId == awayId || homeName is null || awayName is null
                || !MatchesTeamId(game, "homeTeamId", homeId) || !MatchesTeamId(game, "awayTeamId", awayId))
                throw new NbaLiveSourceException("identity", "NBA.com ev sahibi ve deplasman takımları doğrulanamadı.");

            var homeScore = Score(home, "score");
            var awayScore = Score(away, "score");
            var playByPlay = Get(props, "playByPlay");
            var actions = Text(playByPlay, "gameId") == nbaGameId ? Get(playByPlay, "actions") : default;
            var payloadConfirmsHalf = IsHalftimeStatus(Text(game, "gameStatusText")) || HasSecondQuarterEnd(actions, homeScore, awayScore);
            var state = ReadState(game, actions, displayedStatus, payloadConfirmsHalf);
            var seconds = state is NbaLiveState.FirstQuarter or NbaLiveState.SecondQuarter
                ? ReadSeconds(Text(game, "gameClock"), 12 * 60) : null;
            if (state != NbaLiveState.Halftime)
                return new(nbaGameId, homeName, awayName, state, seconds, null, null, null, sourceUrl);
            // The live header can advance before the underlying box-score document catches up.
            if (!payloadConfirmsHalf)
                return new(nbaGameId, homeName, awayName, state, null, null, null, null, sourceUrl,
                    StatisticsIssue: "NBA.com canlı başlığı devreyi gösteriyor, Box Score henüz güncellenmedi.");

            var homeMismatch = homeScore.HasValue && !MatchesFirstHalfScore(home, homeScore);
            var awayMismatch = awayScore.HasValue && !MatchesFirstHalfScore(away, awayScore);
            if (homeMismatch) homeScore = null;
            if (awayMismatch) awayScore = null;
            var playerIds = new HashSet<string>(StringComparer.Ordinal);
            var homeBox = homeScore is { } hs ? ReadTeam(home, homeId, homeName, hs, playerIds) : null;
            var awayBox = awayScore is { } aws ? ReadTeam(away, awayId, awayName, aws, playerIds) : null;
            var statistics = homeBox is not null && awayBox is not null ? new HalftimeBoxScore(homeBox, awayBox) : null;
            var complete = statistics is not null && Complete(statistics.Home, homeScore!.Value) && Complete(statistics.Away, awayScore!.Value);
            var issue = complete ? null : (homeMismatch || awayMismatch, homeScore.HasValue && awayScore.HasValue, statistics) switch
            {
                (true, _, _) => "NBA.com devre skoru ilk iki çeyrekle uyuşmuyor.",
                (_, false, _) => "NBA.com iki takımın devre skorunu henüz göstermiyor.",
                (_, _, null) => "NBA.com takım veya oyuncu tablosu eksik ya da devre skoruyla uyuşmuyor.",
                _ => "NBA.com takım veya oyuncu tablosunda eksik alanlar var."
            };
            return new(nbaGameId, homeName, awayName, state, null, homeScore, awayScore, statistics, sourceUrl, complete, issue);
        }
        catch (JsonException)
        {
            throw new NbaLiveSourceException("box-score", "NBA.com Box Score veri belgesi okunamadı.");
        }
    }

    private static NbaLiveState ReadState(JsonElement game, JsonElement actions, string? displayedStatus, bool payloadConfirmsHalf)
    {
        var status = Number(game, "gameStatus");
        var period = Number(game, "period");
        var text = Text(game, "gameStatusText")?.ToUpperInvariant();
        if (text is "POSTPONED" or "CANCELED" or "CANCELLED") return NbaLiveState.PostponedOrCancelled;
        if (status == 3 || (status == 2 && period >= 3)) return NbaLiveState.SecondHalfOrFinal;
        var visible = displayedStatus?.Trim().ToUpperInvariant();
        if (status is 1 or 2 && (IsSecondHalfOrFinal(text) || IsSecondHalfOrFinal(visible)
            || (actions.ValueKind == JsonValueKind.Array && actions.EnumerateArray().Any(action => Number(action, "period") >= 3))))
            return NbaLiveState.SecondHalfOrFinal;
        if (status == 1 && period == 0) return NbaLiveState.Scheduled;
        if (status == 2 && period == 1) return NbaLiveState.FirstQuarter;
        if (status == 2 && period == 2)
            return payloadConfirmsHalf || IsHalftimeStatus(visible) ? NbaLiveState.Halftime : NbaLiveState.SecondQuarter;
        throw new NbaLiveSourceException("status", "NBA.com maç durumu ve periyodu doğrulanamadı.");
    }

    private static bool IsHalftimeStatus(string? status) => status?.ToUpperInvariant() is "HALF" or "HALFTIME" or "Q2 END";

    private static bool IsSecondHalfOrFinal(string? status) => status is not null
        && (status is "Q3" or "Q4" or "OT" or "FINAL"
            || status.StartsWith("Q3 ", StringComparison.Ordinal) || status.StartsWith("Q4 ", StringComparison.Ordinal)
            || status.StartsWith("OT ", StringComparison.Ordinal) || status.StartsWith("FINAL/", StringComparison.Ordinal));

    private static bool HasSecondQuarterEnd(JsonElement actions, short? homeScore, short? awayScore) =>
        homeScore.HasValue && awayScore.HasValue && actions.ValueKind == JsonValueKind.Array
        && actions.EnumerateArray().Any(action => Number(action, "period") == 2
            && Text(action, "actionType") == "period" && Text(action, "subType") == "end"
            && Score(action, "scoreHome") == homeScore && Score(action, "scoreAway") == awayScore);

    private static bool MatchesFirstHalfScore(JsonElement team, short? score)
    {
        if (score is null) return false;
        var periods = Get(team, "periods");
        if (periods.ValueKind != JsonValueKind.Array) return true;
        var first = periods.EnumerateArray().Where(period => Number(period, "period") is 1 or 2).ToArray();
        var scores = first.Select(period => Score(period, "score")).ToArray();
        return !periods.EnumerateArray().Any(period => Number(period, "period") >= 3 && Score(period, "score") > 0)
            && (first.Length == 0 || (first.Length == 2 && first.Select(period => Number(period, "period")).Distinct().Count() == 2
                && scores.All(value => value.HasValue) && scores.Sum(value => (int?)value) == score));
    }

    private static HalftimeTeam? ReadTeam(JsonElement team, string id, string name, short score, HashSet<string> playerIds)
    {
        var totals = ReadStats(Get(team, "statistics"), team: true);
        var sourcePlayers = Get(team, "players");
        var players = new List<HalftimePlayer>();
        if (sourcePlayers.ValueKind == JsonValueKind.Array)
        {
            if (sourcePlayers.GetArrayLength() > 100) return null;
            foreach (var player in sourcePlayers.EnumerateArray())
            {
                var playerId = Id(player, "personId");
                var nameParts = $"{Text(player, "firstName")} {Text(player, "familyName")}".Trim();
                if (playerId is null || nameParts.Length == 0 || !playerIds.Add(playerId)) return null;
                var position = Text(player, "position");
                var stats = ReadStats(Get(player, "statistics"), team: false);
                if (stats?.SecondsPlayed > 24 * 60) return null;
                players.Add(new(playerId, nameParts, position, Boolean(player, "starter") ?? (position is not null ? true : null),
                    Boolean(player, "played") ?? (stats?.SecondsPlayed > 0 || stats?.Pts > 0 ? true : null), Text(player, "comment"), stats));
            }
            if (players.Count(player => player.Starter is true) == 5)
                players = players.Select(player => player.Starter is null ? player with { Starter = false } : player).ToList();
        }
        if (totals?.SecondsPlayed > 120 * 60 || (totals?.Pts is { } points && points != score)
            || players.Sum(player => player.Stats?.SecondsPlayed ?? 0) > 120 * 60 + 30
            || players.Sum(player => player.Stats?.Pts ?? 0) > score
            || (totals is null && players.Count == 0)) return null;
        return new(id, name, totals, players);
    }

    private static bool Complete(HalftimeTeam team, short score) => team.Stats is { SecondsPlayed: 7200, Pts: not null }
        && team.Players.Count >= 5 && team.Players.Count(player => player.Played == true) >= 5
        && team.Players.Where(player => player.Played == true).All(player => player.Stats is
            { SecondsPlayed: not null, Pts: not null, Reb: not null, Ast: not null, Tov: not null, Pf: not null,
                Fgm: not null, Fga: not null, Fg3m: not null, Fg3a: not null, Ftm: not null, Fta: not null })
        && Math.Abs(team.Players.Sum(player => player.Stats?.SecondsPlayed ?? 0) - 7200) <= 30
        && team.Players.Sum(player => player.Stats?.Pts ?? 0) == score;

    // The observed team `turnovers` value sums players and can omit team-only turnovers.
    private static HalftimeStats? ReadStats(JsonElement stats, bool team) =>
        stats.ValueKind != JsonValueKind.Object || !stats.EnumerateObject().Any() ? null : new(
        SecondsPlayed: ReadSeconds(Text(stats, "minutes"), 1000 * 60), Pts: Count(stats, "points"), Reb: Count(stats, "reboundsTotal"),
        Ast: Count(stats, "assists"), Tov: Count(stats, team ? "turnoversTotal" : "turnovers"), Pf: Count(stats, "foulsPersonal"),
        Fgm: Count(stats, "fieldGoalsMade"), Fga: Count(stats, "fieldGoalsAttempted"), Fg3m: Count(stats, "threePointersMade"),
        Fg3a: Count(stats, "threePointersAttempted"), Ftm: Count(stats, "freeThrowsMade"), Fta: Count(stats, "freeThrowsAttempted"),
        Orb: Count(stats, "reboundsOffensive"), Drb: Count(stats, "reboundsDefensive"), Stl: Count(stats, "steals"),
        Blk: Count(stats, "blocks"), PlusMinus: Number(stats, "plusMinusPoints"));

    private static int? ReadSeconds(string? clock, int max)
    {
        if (clock is null) return null;
        if (clock.StartsWith("PT", StringComparison.Ordinal))
        {
            try
            {
                var seconds = XmlConvert.ToTimeSpan(clock).TotalSeconds;
                return seconds >= 0 && seconds <= max ? (int)Math.Ceiling(seconds) : null;
            }
            catch (Exception error) when (error is FormatException or OverflowException) { return null; }
        }
        var parts = clock.Split(':');
        return parts.Length == 2 && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var second) && second < 60
            && minutes <= max / 60 && minutes * 60 + second <= max ? minutes * 60 + second : null;
    }

    private static JsonElement Get(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;
    private static string? Text(JsonElement item, string name) => Get(item, name) is { ValueKind: JsonValueKind.String } value
        && value.GetString() is { } text && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;
    private static int? Number(JsonElement item, string name) => Get(item, name) is { ValueKind: JsonValueKind.Number } value
        && value.TryGetInt32(out var number) ? number : null;
    private static int? Count(JsonElement item, string name) => Number(item, name) is >= 0 and <= 10000 and var count ? count : null;
    private static short? Score(JsonElement item, string name) =>
        (Number(item, name) ?? (short.TryParse(Text(item, name), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null))
            is >= 0 and <= short.MaxValue and var score ? (short)score : null;
    private static string? Id(JsonElement item, string name) => (Text(item, name) ?? Number(item, name)?.ToString(CultureInfo.InvariantCulture))
        is { Length: > 0 and <= 12 } id && id.All(char.IsAsciiDigit) && id.Any(character => character != '0') ? id : null;
    private static bool MatchesTeamId(JsonElement game, string field, string id) =>
        Get(game, field).ValueKind == JsonValueKind.Undefined || Id(game, field) == id;
    private static string? TeamName(JsonElement team) => Text(team, "teamCity") is { } city && Text(team, "teamName") is { } name
        ? $"{city} {name}" : null;
    private static bool? Boolean(JsonElement item, string name) => Get(item, name).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };
}

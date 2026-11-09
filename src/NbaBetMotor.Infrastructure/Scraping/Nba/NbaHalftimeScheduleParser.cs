using System.Globalization;
using System.Text.Json;
using NbaBetMotor.Application.Halftime;

namespace NbaBetMotor.Infrastructure.Scraping.Nba;

public static class NbaHalftimeScheduleParser
{
    private static readonly TimeZoneInfo Eastern = TimeZoneInfo.FindSystemTimeZoneById("America/New_York");

    // NBA game cards expose the official tricode and nickname, but no city or full name.
    private static readonly IReadOnlyDictionary<string, string> TeamNames = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ATL"] = "Atlanta Hawks", ["BOS"] = "Boston Celtics", ["BKN"] = "Brooklyn Nets",
        ["CHA"] = "Charlotte Hornets", ["CHI"] = "Chicago Bulls", ["CLE"] = "Cleveland Cavaliers",
        ["DAL"] = "Dallas Mavericks", ["DEN"] = "Denver Nuggets", ["DET"] = "Detroit Pistons",
        ["GSW"] = "Golden State Warriors", ["HOU"] = "Houston Rockets", ["IND"] = "Indiana Pacers",
        ["LAC"] = "LA Clippers", ["LAL"] = "Los Angeles Lakers", ["MEM"] = "Memphis Grizzlies",
        ["MIA"] = "Miami Heat", ["MIL"] = "Milwaukee Bucks", ["MIN"] = "Minnesota Timberwolves",
        ["NOP"] = "New Orleans Pelicans", ["NYK"] = "New York Knicks", ["OKC"] = "Oklahoma City Thunder",
        ["ORL"] = "Orlando Magic", ["PHI"] = "Philadelphia 76ers", ["PHX"] = "Phoenix Suns",
        ["POR"] = "Portland Trail Blazers", ["SAC"] = "Sacramento Kings", ["SAS"] = "San Antonio Spurs",
        ["TOR"] = "Toronto Raptors", ["UTA"] = "Utah Jazz", ["WAS"] = "Washington Wizards"
    };

    public static IReadOnlyList<NbaScheduledFixture> Parse(string json, DateOnly easternDate)
    {
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
        var props = Property(Property(document.RootElement, "props"), "pageProps");
        var feed = Property(props, "gameCardFeed");
        var modules = Property(feed, "modules");
        if (Text(props, "selectedDate") != easternDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            || Property(props, "hasError").ValueKind != JsonValueKind.False
            || Property(feed, "nextPageToken").ValueKind != JsonValueKind.Null || modules.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("NBA fikstür tarihi veya tam maç listesi doğrulanamadı.");

        var fixtures = new Dictionary<string, NbaScheduledFixture>(StringComparer.Ordinal);
        foreach (var module in modules.EnumerateArray())
        {
            var cards = Property(module, "cards");
            if (cards.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("NBA fikstür kartları okunamadı.");
            foreach (var card in cards.EnumerateArray())
            {
                if (Text(card, "cardType") != "game") continue;
                var game = Property(card, "cardData");
                var league = Text(game, "leagueId") ?? throw new InvalidDataException("NBA fikstür ligi doğrulanamadı.");
                if (league != "00" || Text(game, "gameStatusText")?.ToUpperInvariant() is "POSTPONED" or "CANCELED" or "CANCELLED") continue;

                var id = Text(game, "gameId");
                var home = Text(Property(game, "homeTeam"), "teamTricode");
                var away = Text(Property(game, "awayTeam"), "teamTricode");
                var utc = Text(game, "gameTimeUtc");
                if (id is not { Length: 10 } || !id.All(char.IsAsciiDigit) || home is null || away is null || home == away
                    || !TeamNames.TryGetValue(home, out var homeName) || !TeamNames.TryGetValue(away, out var awayName)
                    || utc is not { Length: >= 20 } || utc[10] != 'T' || !(utc.EndsWith('Z') || utc.EndsWith("+00:00", StringComparison.Ordinal))
                    || !DateTimeOffset.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.None, out var tipoff)
                    || Math.Abs(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(tipoff, Eastern).DateTime).DayNumber - easternDate.DayNumber) > 1)
                    throw new InvalidDataException("NBA fikstüründe maç kimliği, takım veya UTC başlangıç saati doğrulanamadı.");

                var fixture = new NbaScheduledFixture(id, homeName, awayName, tipoff.ToUniversalTime());
                if (!fixtures.TryAdd(id, fixture) && fixtures[id] != fixture)
                    throw new InvalidDataException("NBA fikstüründe aynı maç için farklı bilgiler bulundu.");
            }
        }
        return fixtures.Values.OrderBy(fixture => fixture.ScheduledStartAtUtc).ThenBy(fixture => fixture.NbaGameId, StringComparer.Ordinal).ToArray();
    }

    private static JsonElement Property(JsonElement value, string name) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(name, out var property) ? property : default;

    private static string? Text(JsonElement value, string name) =>
        Property(value, name) is { ValueKind: JsonValueKind.String } text ? text.GetString() : null;
}

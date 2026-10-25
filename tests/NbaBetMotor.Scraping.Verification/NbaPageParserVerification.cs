using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.Scraping.Nba;

static class NbaPageParserVerification
{
    private static readonly Uri SourceUrl = new("https://www.nba.com/game/cle-vs-phi-0022600006/box-score");
    private static int _checks;

    public static void Run()
    {
        using var fixture = Assembly.GetExecutingAssembly().GetManifestResourceStream("NbaSourceFixtures.cle-phi-0022600006.next-data.json")
            ?? throw new InvalidOperationException("The observed NBA Next.js fixture is missing.");
        using var reader = new StreamReader(fixture);
        var json = reader.ReadToEnd();
        var parser = new NbaPageParser();
        var source = parser.Parse(json, SourceUrl, "0022600006", 2027);
        Assert(source.SourceGameId == "0022600006" && source.SeasonEndYear == 2027 && source.GameType == GameTypes.RegularSeason,
            "Observed NBA identities and explicit season classification are preserved");
        Assert(source.GameDate == new DateOnly(2026, 10, 22) && source.ScheduledStartAt == new DateTimeOffset(2026, 10, 22, 23, 0, 0, TimeSpan.Zero)
            && source.ElapsedSeconds == 9600 && source.Attendance == 21423 && source.OvertimeCount == 0,
            "Observed source date, UTC tip time, duration and attendance retain their units");
        Assert(source.AwayTeam is { SourceTeamId: "1610612739", Tricode: "CLE", Score: 106 }
            && source.HomeTeam is { SourceTeamId: "1610612755", Tricode: "PHI", Score: 114 }, "Home/away source identities and final scores match the actual page");
        Assert(source.HomeTeam.Periods.Select(value => value.Score).SequenceEqual(new[] { 18, 27, 37, 32 })
            && source.AwayTeam.Periods.Count == 4, "Observed quarter line scores remain distinct from absent quarter box-score datasets");
        Assert(source.HomeTeam.Players.Count == 17 && source.AwayTeam.Players.Count == 17
            && source.HomeTeam.Players.Count(value => value.IsStarter == true) == 5, "The source roster and starting-position evidence are retained");
        var maxey = source.HomeTeam.Players.Single(value => value.SourcePlayerId == "1630178");
        Assert(maxey.FullName == "Tyrese Maxey" && maxey.Statistics is { SecondsPlayed: 2499, Pts: 32, Tov: 2, PlusMinus: 19 }, "Verified player JSON keys map to canonical stat names and seconds");
        Assert(source.AwayTeam.Players[0].Statistics?.PlusMinus == -19 && source.AwayTeam.Players[0].Statistics?.Fg3m == 0,
            "Signed plus/minus and explicitly recorded zero remain valid");
        Assert(source.HomeTeam.Statistics is { SecondsPlayed: 14400, Fgm: 42, Fga: 92, Tov: null }
            && source.HomeTeam.Players.Where(value => value.Statistics is not null).Sum(value => value.Statistics!.Tov) == 16,
            "Player-summed NBA turnovers are not mistaken for total team turnovers");
        Assert(source.Warnings.Count == 2 && source.Warnings.Single(value => value.SourceTeamId == "1610612755") is
            { Statistic: "tov", SourceStatistic: "turnovers", RawValue: "16", Reason: "team_total_turnovers_unverified" }, "Ambiguous team TOV retains the exact source value and reason");
        Assert(source.AwayTeam.Players.Single(value => value.SourcePlayerId == "1628418") is { ParticipationStatus: ParticipationStatuses.Dnp, Statistics: null }
            && source.AwayTeam.Players.Single(value => value.SourcePlayerId == "1631215") is { ParticipationStatus: ParticipationStatuses.Inactive, Statistics: null },
            "DNP and inactive numeric placeholders never create played-player facts");
        var html = "<html><script id='__NEXT_DATA__' type='application/json'>" + json + "</script></html>";
        Assert(JsonSerializer.Serialize(parser.Parse(html, SourceUrl, "0022600006", 2027)) == JsonSerializer.Serialize(source),
            "HTML script and raw Next.js JSON use the same validation path");
        Assert(parser.Parse(json, new Uri("https://www.nba.com/game/cle-vs-phi-0022600006"), "0022600006", 2027).SourceGameId == source.SourceGameId,
            "The observed base game page is also accepted");

        // Mutations below are synthetic negative/edge cases derived from the observed fixture.
        ParsedNbaGame Changed(Action<JsonObject, JsonObject, JsonObject> edit)
        {
            var root = JsonNode.Parse(json)!.AsObject();
            var props = root["props"]!["pageProps"]!.AsObject();
            edit(root, props["game"]!.AsObject(), props["analyticsObject"]!.AsObject());
            return parser.Parse(root.ToJsonString(), SourceUrl, "0022600006", 2027);
        }
        Throws(() => Changed((_, _, analytics) => analytics["seasonType"] = "Playoffs"), "Postseason is rejected even when the game ID is familiar");
        Throws(() => Changed((_, _, analytics) => analytics["season"] = 2025), "An incorrect season is rejected");
        Throws(() => Changed((_, game, _) => game["gameStatus"] = 2), "A non-final game cannot create a final batch");
        Throws(() => Changed((_, game, _) => game["gameId"] = "0022600007"), "A mismatching source game ID is rejected");
        Throws(() => Changed((_, _, analytics) => analytics["gameID"] = "0022600007"), "Analytics and game identities must agree");
        Throws(() => Changed((_, game, _) => game["homeTeamId"] = 1610612739), "Home/away team metadata cannot contradict the team payload");
        Throws(() => Changed((_, game, _) => game["gameTimeUTC"] = "2026-10-22T23:00:00"), "An ambiguous local timestamp is rejected");
        Throws(() => Changed((_, game, _) => game["homeTeam"]!["periods"]![1]!["period"] = 1), "Duplicate or missing periods are rejected");
        Throws(() => Changed((_, game, _) => game["homeTeam"]!["periods"]![0]!["score"] = 19), "Line-score totals must match the final score");
        Throws(() => Changed((_, game, _) => game["homeTeam"]!["players"]![0]!["personId"] = 1631212), "One source player cannot appear for both teams");
        Throws(() => Changed((_, game, _) => game["awayTeam"]!["players"]![10]!["statistics"]!["points"] = 1), "Non-playing rows cannot hide nonzero statistics");
        Throws(() => Changed((_, game, _) => game["awayTeam"]!["players"]![10]!["comment"] = "Unverified status"), "An unobserved participation status is rejected");
        Throws(() => Changed((_, game, _) => game["awayTeam"]!["players"]![0]!["statistics"]!["minutes"] = "30:99"), "Malformed minutes are rejected");
        var absent = Changed((_, game, _) => game["awayTeam"]!["players"]![0]!["statistics"]!.AsObject().Remove("assists"));
        Assert(absent.AwayTeam.Players[0].Statistics?.Ast is null, "An absent source count remains null");
        var neutral = Changed((_, game, _) => game["isNeutral"] = true);
        Assert(neutral.NeutralSite, "The observed isNeutral key preserves neutral-site semantics");
        var negative = Changed((_, game, _) => game["awayTeam"]!["players"]![0]!["statistics"]!["assists"] = -1);
        Assert(negative.AwayTeam.Players[0].Statistics?.Ast is null && negative.Warnings.Any(value => value is { Statistic: "ast", RawValue: "-1", SourceStatistic: "assists", Reason: "negative_value" }),
            "An invalid numeric value is withheld with exact source-key evidence");
        var shots = Changed((_, game, _) => game["awayTeam"]!["players"]![0]!["statistics"]!["fieldGoalsMade"] = 8);
        Assert(shots.AwayTeam.Players[0].Statistics is { Fgm: null, Fga: null }, "Contradictory shot counts are withheld together");
        var zero = Changed((_, game, _) => game["awayTeam"]!["players"]![0]!["statistics"]!["minutes"] = "0:00");
        Assert(zero.AwayTeam.Players[0] is { ParticipationStatus: ParticipationStatuses.Played, Statistics.SecondsPlayed: 0 },
            "Explicit 0:00 does not silently change a played player to DNP");
        Throws(() => parser.Parse("<h1>Access Denied</h1>", SourceUrl, "0022600006", 2027), "An HTML access-denied body is rejected");
        Throws(() => parser.Parse(html + "<script id='__NEXT_DATA__' type='application/json'>{}</script>", SourceUrl, "0022600006", 2027), "Duplicate game scripts are rejected");
        Throws(() => parser.Parse(json.Replace("\"gameStatus\":3", "\"gameStatus\":2,\"gameStatus\":3", StringComparison.Ordinal), SourceUrl, "0022600006", 2027), "Duplicate JSON properties cannot override validation");
        Throws(() => parser.Parse(json, new Uri("https://example.com/game/cle-vs-phi-0022600006"), "0022600006", 2027), "A different source host is rejected");

        var teamIds = new Dictionary<string, long> { [source.AwayTeam.SourceTeamId] = 101, [source.HomeTeam.SourceTeamId] = 102 };
        var playerIds = source.AwayTeam.Players.Concat(source.HomeTeam.Players).Select((value, index) => (value.SourcePlayerId, Id: (long)index + 1))
            .ToDictionary(value => value.SourcePlayerId, value => value.Id);
        var gameIdentity = new Game { GameId = 50, SeasonId = 6, GameDate = source.GameDate };
        var batch = NbaBatchBuilder.Build(source, gameIdentity, 44, teamIds, playerIds);
        Assert(batch.Provider == SourceProviders.Nba && batch.SourceGameId == source.SourceGameId && batch.Game.BrefGameId is null
            && batch.GameTeams.Count == 2 && batch.GameScopes.Count == 5, "The batch builder binds resolved IDs without inventing BRef identities");
        Assert(batch.PlayerBoxScores.Count == 19 && batch.PlayerBoxScores.All(value => value.ScopeNo == 0) && batch.GamePlayers.Count == 34
            && batch.TeamAdvanced.Count == 0 && batch.PlayerAdvanced.Count == 0 && batch.LineScores.Count == 8,
            "Only observed full-game basic facts and period line scores are generated");
        Assert(batch.Coverage.Count == 48 && batch.Coverage.Where(value => value.ScopeNo > 0 && value.Dataset != BoxScoreDatasets.LineScore)
            .All(value => value.State == BoxScoreCoverageStates.Unavailable), "Unavailable period-basic and advanced datasets are explicit");
        Assert(batch.TeamBoxScores.All(value => value.Tov is null) && batch.Warnings.Count == 2 && batch.Warnings.All(value => value.SourceSnapshotId == 44),
            "Ambiguous team TOV evidence binds to canonical teams and the real snapshot");
        Throws(() => NbaBatchBuilder.Build(source, gameIdentity, 44, teamIds, new Dictionary<string, long>()), "Unresolved source players cannot enter a canonical batch");
        Assert(gameIdentity.Status == GameStatuses.Scheduled, "Building a final batch leaves the supplied canonical game untouched");
        Console.WriteLine($"NBA page parser verification passed: {_checks} assertions using observed Next.js data and labeled synthetic mutations.");
    }

    private static void Throws(Action action, string message)
    {
        try { action(); } catch (Exception exception) when (exception is InvalidDataException or ArgumentException) { Assert(true, message); return; }
        throw new InvalidOperationException(message);
    }
    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        _checks++;
    }
}

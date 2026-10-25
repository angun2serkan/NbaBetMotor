using System.Text;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.Scraping.Parsing;

static class BoxScoreParserVerification
{
    // These deliberately small source-shaped fixtures are synthetic, not fetched NBA data.
    private static int _checks;
    public static void Run()
    {
        var parser = new BoxScoreHtmlParser();
        var context = Context();
        var html = Fixture();
        var identities = parser.GetPlayers(html);
        Assert(identities.Count == 8 && identities.All(player => player.PlayerId == 0), "Only source full-game rosters and inactive footer provide unresolved player identities");
        Assert(identities.Any(player => player.FullName == "Sample Center & Guard"), "HTML entities in source names are decoded");
        var batch = parser.Parse(html, context);
        GameImportValidator.Validate(RunContext(), batch);
        Assert(batch.Game.Status == GameStatuses.Final && context.Game.Status == GameStatuses.Scheduled, "Parsing creates a final game without mutating scheduled input");
        Assert(batch.Game.OvertimeCount == 2 && batch.GameScopes.Count == 7, "Two overtimes produce full-game plus Q1-Q4 and OT1-OT2 scopes");
        Assert(batch.GameScopes[0].DurationSeconds == 3480 && batch.GameScopes[5].DurationSeconds == 300, "Scope durations include overtime correctly");
        Assert(batch.LineScores.Count == 12 && batch.LineScores.Where(row => row.TeamSeasonId == 101).Sum(row => row.Pts) == 124, "Both line-score teams retain all six source periods");
        Assert(batch.GameTeams.Single(row => row.Side == GameSides.Away).ReportedScore == 124 && batch.GameTeams.Single(row => row.Side == GameSides.Home).ReportedScore == 125, "Source home-away sides and final scores match schedule");
        Assert(batch.Coverage.Count == 68, "Every team and scope has all applicable coverage entries");
        Assert(batch.GamePlayers.Count == 8 && batch.GamePlayers.Single(row => row.PlayerId == 1).IsStarter == true && batch.GamePlayers.Single(row => row.PlayerId == 2).IsStarter == false, "Starters and reserves are preserved");
        Assert(batch.GamePlayers.Single(row => row.PlayerId == 3).ParticipationStatus == ParticipationStatuses.Dnp && batch.GamePlayers.Single(row => row.PlayerId == 4).ParticipationStatus == ParticipationStatuses.Dnd && batch.GamePlayers.Single(row => row.PlayerId == 5).ParticipationStatus == ParticipationStatuses.Inactive, "DNP, DND, and inactive statuses remain in the game roster");
        Assert(batch.PlayerBoxScores.All(row => row.PlayerId is not (3 or 4 or 5)), "Non-playing players never produce numeric facts");
        Assert(batch.GamePlayers.Where(row => row.PlayerId is 7 or 8).All(row => row.ParticipationStatus == ParticipationStatuses.Inactive && row.IsStarter is null) && batch.PlayerBoxScores.All(row => row.PlayerId is not (7 or 8)), "Inactive footer players belong to their source teams without fabricated appearances");
        var player = batch.PlayerBoxScores.Single(row => row.PlayerId == 1 && row.ScopeNo == 0);
        Assert(player.SecondsPlayed == 2933 && player.PlusMinus == -9 && player.GameScore == -2.7m, "Minutes:seconds and signed statistics retain source units");
        Assert(player.Orb is null && player.Fg3m == 0, "Absent source statistics remain null while explicit zero remains zero");
        var zero = batch.PlayerBoxScores.Single(row => row.PlayerId == 2 && row.ScopeNo == 0);
        Assert(zero.SecondsPlayed == 0 && zero.ParticipatedInScope == true, "A numeric 0:00 full-game row still means participation");
        Assert(batch.PlayerBoxScores.Single(row => row.PlayerId == 2 && row.ScopeNo == 1).ParticipatedInScope == false, "Explicit quarter non-appearance differs from a numeric 0:00 appearance");
        foreach (var blankReason in new[] { "&nbsp;", "&#160;", "", " \t\r\n" })
        {
            var blankPeriods = parser.Parse(html.Replace(ReasonRow("visitor02", "Did Not Play"),
                ReasonRow("visitor02", blankReason), StringComparison.Ordinal), context);
            GameImportValidator.Validate(RunContext(), blankPeriods);
            var nonAppearances = blankPeriods.PlayerBoxScores.Where(row => row.PlayerId == 2 && row.ScopeNo > 0).ToArray();
            Assert(nonAppearances.Length == 6 && nonAppearances.All(row => row.ParticipatedInScope == false),
                "A present blank reason cell identifies quarter and overtime non-appearances");
            Assert(nonAppearances.All(row => row.SecondsPlayed is null && row.Pts is null && row.Fgm is null && row.PlusMinus is null && row.GameScore is null),
                "Blank period reason cells never fabricate numeric statistics");
            Assert(blankPeriods.GamePlayers.Single(row => row.PlayerId == 2).ParticipationStatus == ParticipationStatuses.Played &&
                blankPeriods.PlayerBoxScores.Single(row => row.PlayerId == 2 && row.ScopeNo == 0).ParticipatedInScope == true,
                "A period non-appearance does not change full-game participation");
        }
        var numericPeriods = parser.Parse(html.Replace(ReasonRow("visitor02", "Did Not Play"),
            BasicRow("visitor02", "0:00", false, true), StringComparison.Ordinal), context);
        GameImportValidator.Validate(RunContext(), numericPeriods);
        Assert(numericPeriods.PlayerBoxScores.Where(row => row.PlayerId == 2 && row.ScopeNo > 0)
            .All(row => row.ParticipatedInScope == true && row.SecondsPlayed == 0 && row.Pts == 0),
            "Numeric 0:00 quarter and overtime rows retain real zero-valued appearances");
        Throws(() => parser.Parse(html.Replace(ReasonRow("visitor02", "Did Not Play"),
            ReasonRow("visitor02", "&nbsp;").Replace("</tr>", "<td data-stat='pts'>1</td></tr>", StringComparison.Ordinal),
            StringComparison.Ordinal), context), "A blank period reason cannot hide positive recorded activity");
        Throws(() => parser.Parse(html.Replace(ReasonRow("visitor02", "Did Not Play"),
            ReasonRow("visitor02", "&nbsp;").Replace("data-stat='reason'", "data-stat='unknown_reason'", StringComparison.Ordinal),
            StringComparison.Ordinal), context), "A malformed empty row without a recognized reason cell remains invalid");
        Throws(() => parser.Parse(html.Replace(BasicRow("visitor02", "0:00", false, true),
            ReasonRow("visitor02", "&nbsp;"), StringComparison.Ordinal), context),
            "A blank full-game reason cannot be mistaken for a valid played row");
        var advanced = batch.PlayerAdvanced.Single(row => row.PlayerId == 1 && row.ScopeNo == 0);
        Assert(advanced.TsRatio == 1.250m && advanced.OrbRatio == .331m && advanced.UsgRatio == .254m && advanced.Bpm == -4.3m, "Decimal fractions, percentage ratios, and signed advanced stats use correct units");
        Assert(batch.Warnings.Count == 0, "Valid signed values and ratios above one are not anomalies");
        var badPercent = parser.Parse(html.Replace("data-stat='ast_pct'>11.1", "data-stat='ast_pct'>-505.3", StringComparison.Ordinal), context);
        GameImportValidator.Validate(RunContext(), badPercent);
        var astWarning = badPercent.Warnings.Single(x => x.PlayerId == 1 && x.Statistic == "astRatio");
        Assert(badPercent.PlayerAdvanced.Single(x => x.PlayerId == 1 && x.ScopeNo == 0).AstRatio is null
            && badPercent.PlayerBoxScores.Single(x => x.PlayerId == 1 && x.ScopeNo == 0).Ast == 7,
            "An invalid advanced ratio is null without erasing the basic assist count");
        Assert(astWarning.RawValue == "-505.3" && astWarning.SourceStatistic == "ast_pct"
            && astWarning.SourceSnapshotId == 22 && astWarning.ScopeNo == 0 && astWarning.Reason == "negative_value",
            "The original source percentage, scope, reason and snapshot remain recoverable");
        Assert(badPercent.PlayerAdvanced.Single(x => x.PlayerId == 1 && x.ScopeNo == 0).Bpm == -4.3m
            && badPercent.PlayerAdvanced.Single(x => x.PlayerId == 1 && x.ScopeNo == 0).TsRatio == 1.250m,
            "Sanitizing an invalid ratio leaves legitimate signed and estimated metrics intact");
        var upperBound = parser.Parse(html.Replace("data-stat='fg3a_per_fga_pct'>.333", "data-stat='fg3a_per_fga_pct'>1.1", StringComparison.Ordinal), context);
        GameImportValidator.Validate(RunContext(), upperBound);
        Assert(upperBound.PlayerAdvanced.All(x => x.ThreePaRate is null)
            && upperBound.Warnings.All(x => x.Statistic == "threePaRate" && x.Reason == "above_one"),
            "Only the strictly bounded attempt-share ratio has an upper bound of one");
        var badCount = parser.Parse(html.Replace("data-stat='ast'>7", "data-stat='ast'>-1", StringComparison.Ordinal), context);
        GameImportValidator.Validate(RunContext(), badCount);
        Assert(badCount.PlayerBoxScores.Single(x => x.PlayerId == 1 && x.ScopeNo == 1).Ast is null
            && badCount.Warnings.Any(x => x.PlayerId == 1 && x.ScopeNo == 1 && x.RawValue == "-1"),
            "Negative quarter counts produce scoped warnings, never invented zeros");
        var conflictingShots = parser.Parse(html.Replace("data-stat='fg'>12", "data-stat='fg'>30", StringComparison.Ordinal), context);
        GameImportValidator.Validate(RunContext(), conflictingShots);
        Assert(conflictingShots.PlayerBoxScores.Single(x => x.PlayerId == 1 && x.ScopeNo == 0) is { Fgm: null, Fga: null }
            && conflictingShots.Warnings.Any(x => x.Statistic == "fgm" && x.RawValue == "30" && x.Reason == "inconsistent_shooting_counts"),
            "Contradictory shooting counts are both withheld and preserve their original values");
        var bigRating = parser.Parse(html.Replace("data-stat='off_rtg'>110", "data-stat='off_rtg'>100000000", StringComparison.Ordinal), context);
        Assert(bigRating.PlayerAdvanced.All(x => x.OffensiveRating is null)
            && bigRating.Warnings.Any(x => x.Reason == "out_of_range"), "Decimal overflow cannot abort the whole game import");

        var team = batch.TeamAdvanced.Single(row => row.TeamSeasonId == 101 && row.ScopeNo == 0);
        Assert(team.Pace == 92.8m && team.EfgRatio == .500m && team.TovRatio == .184m && team.OrbRatio == .372m && team.FtPerFga == .278m, "Four Factors merge into full-game team advanced source values");
        Assert(batch.Coverage.Any(row => row.ScopeNo == 1 && row.Dataset == BoxScoreDatasets.PlayerAdvanced && row.State == BoxScoreCoverageStates.Unavailable), "Missing quarter advanced tables remain unavailable");
        Assert(batch.PlayerBoxScores.All(row => row.ScopeNo is >= 0 and <= 6), "Half-game tabs and unrelated scoreboard tables never create scopes or player facts");
        Assert(batch.PlayerBoxScores.All(row => row.SourceSnapshotId == 22) && batch.Coverage.All(row => row.SourceSnapshotId == 22), "All parsed facts retain immutable source evidence identity");
        var sourceStatIds = html.Replace("data-stat='1'", "data-stat='pts1'", StringComparison.Ordinal)
            .Replace("data-stat='2'", "data-stat='pts2'", StringComparison.Ordinal).Replace("data-stat='3'", "data-stat='pts3'", StringComparison.Ordinal)
            .Replace("data-stat='4'", "data-stat='pts4'", StringComparison.Ordinal).Replace("data-stat='OT'", "data-stat='pts_ot1'", StringComparison.Ordinal)
            .Replace("data-stat='2OT'", "data-stat='pts_ot2'", StringComparison.Ordinal).Replace("data-stat='T'", "data-stat='pts'", StringComparison.Ordinal);
        Assert(parser.Parse(sourceStatIds, context).LineScores.Select(row => row.Pts).SequenceEqual(batch.LineScores.Select(row => row.Pts)), "Header-based periods support source pts1, pts_ot1, and pts data-stat aliases");

        var missing = parser.Parse(Fixture(omitQuarter: true), context);
        GameImportValidator.Validate(RunContext(), missing);
        Assert(missing.Coverage.Single(row => row.TeamSeasonId == 101 && row.ScopeNo == 3 && row.Dataset == BoxScoreDatasets.PlayerBasic).State == BoxScoreCoverageStates.Unavailable, "A missing quarter is explicitly unavailable");
        Assert(missing.PlayerBoxScores.All(row => row.TeamSeasonId != 101 || row.ScopeNo != 3) && missing.LineScores.Any(row => row.TeamSeasonId == 101 && row.ScopeNo == 3), "Missing quarter counts are never fabricated from line scores");
        var noAdvanced = parser.Parse(Fixture(omitAdvanced: true), context);
        GameImportValidator.Validate(RunContext(), noAdvanced);
        Assert(noAdvanced.PlayerAdvanced.Count == 0 && noAdvanced.TeamAdvanced.Count == 2, "Four Factors can be available while all player advanced tables are absent");

        Throws(() => parser.Parse(html.Replace("October 21, 2025", "October 22, 2025", StringComparison.Ordinal), context), "A wrong source heading date is rejected");
        Throws(() => parser.Parse(html.Replace("202510210OKC.html", "202510220OKC.html", StringComparison.Ordinal), context), "A wrong canonical game identity is rejected");
        Throws(() => parser.Parse(html.Replace("www.basketball-reference.com/boxscores/", "example.com/boxscores/", StringComparison.Ordinal), context), "A canonical URL on another host is rejected");
        Throws(() => parser.Parse(html, context with { AwayBrefCode = "LAL" }), "A wrong scheduled away team is rejected");
        Throws(() => parser.Parse(html, context with { HomeScore = 126 }), "A schedule-score mismatch is rejected");
        Throws(() => parser.Parse(html.Replace("<td data-stat='T'>124</td>", "<td data-stat='T'>123</td>", StringComparison.Ordinal), context), "Line-score total mismatch is rejected");
        Throws(() => parser.Parse(html.Replace("<th data-stat='2OT'>2OT</th>", "<th data-stat='3OT'>3OT</th>", StringComparison.Ordinal), context), "Noncontiguous overtime headings are rejected");
        Throws(() => parser.Parse(html.Replace("data-stat='pts'", "data-stat='unknown_points'", StringComparison.Ordinal), context), "A present malformed basic table fails rather than masquerading as unavailable");
        Throws(() => parser.Parse(html.Replace("48:53", "48:99", StringComparison.Ordinal), context), "Invalid minutes:seconds source data is rejected");
        Throws(() => parser.Parse(html.Replace("<td data-stat='game_score'>-2.7</td>", "<td data-stat='game_score'>oops</td>", StringComparison.Ordinal), context), "Malformed numeric data is rejected");
        Throws(() => parser.Parse(html.Replace("<td data-stat='reason' colspan='20'>Did Not Play</td>", "<td data-stat='reason' colspan='20'>Did Not Play</td><td data-stat='pts'>1</td>", StringComparison.Ordinal), context), "A non-playing source row cannot contain positive numeric activity");
        var inconsistent = parser.Parse(html.Replace("<td data-stat='pts'>30</td>", "<td data-stat='pts'>31</td>", StringComparison.Ordinal), context);
        Assert(NbaBetMotor.Application.Reviews.ReviewRules.Find(inconsistent).Any(x => x.Code == "line_score" && x.ScopeNo == 1 && x.Expected == 30 && x.Actual == 31),
            "A conflicting basic total is preserved as review evidence without changing the trusted line score");
        Throws(() => parser.Parse(html + "<table id='box-HOU-game-basic'></table>", context), "Duplicate tables are rejected including tables expanded from comments");
        Throws(() => parser.Parse(html + "<table id='box-LAL-game-basic'></table>", context), "Foreign-game team box-score tables are rejected");
        Throws(() => parser.Parse(html + "<table id='box-HOU-ot3-basic'></table>", context), "Extra overtime tables absent from the line score are rejected");
        Throws(() => parser.Parse(html, context with { PlayerIds = new Dictionary<string, long>() }), "Unresolved master player IDs are rejected");
        Assert(parser.ClassifyGame(html) == GameTypes.RegularSeason, "An ordinary game heading classifies as regular season");
        Assert(parser.ClassifyGame(html.Replace("<div class='scorebox_meta'></div>", "<div class='scorebox_meta'>2025 NBA Finals Game 1</div>", StringComparison.Ordinal)) == GameTypes.Playoffs, "Playoff series metadata overrides the generic game heading");
        Assert(parser.ClassifyGame(html.Replace("<div class='scorebox_meta'></div>", "<div class='scorebox_meta'>2025 NBA Play-In Tournament</div>", StringComparison.Ordinal)) == GameTypes.PlayIn, "Play-in metadata is excluded");
        Assert(parser.ClassifyGame(html.Replace("<div class='scorebox_meta'></div>", "<div class='scorebox_meta'>NBA Cup Championship</div>", StringComparison.Ordinal)) == GameTypes.NbaCupFinal, "Cup final metadata is excluded");
        Assert(parser.ClassifyGame("<h1>NBA Cup Final: San Antonio Spurs vs New York Knicks Box Score, December 16, 2025</h1>") == GameTypes.NbaCupFinal, "The source's indexed 2025 NBA Cup Final heading is excluded");
        Assert(parser.ClassifyGame(html.Replace("<div class='scorebox_meta'></div>", "<div class='scorebox_meta'>NBA Cup Group Play</div>", StringComparison.Ordinal)) == GameTypes.RegularSeason, "Ordinary NBA Cup group games still count as regular season");
        Assert(parser.ClassifyGame("<h1>Access Denied</h1>") == GameTypes.Unknown, "An access-denied response is not mistaken for a box score");
        Throws(() => parser.Parse(html.Replace("<div class='scorebox_meta'></div>", "<div class='scorebox_meta'>Western Conference First Round</div>", StringComparison.Ordinal), context), "A postseason box score cannot enter regular-season import");
        var vsHtml = html.Replace("Houston Rockets at Oklahoma City Thunder", "Houston Rockets vs Oklahoma City Thunder", StringComparison.Ordinal);
        var neutralContext = Context(); neutralContext.Game.NeutralSite = true;
        var neutralBatch = parser.Parse(vsHtml, neutralContext);
        GameImportValidator.Validate(RunContext(), neutralBatch);
        Assert(parser.ClassifyGame(vsHtml) == GameTypes.RegularSeason && neutralBatch.Game.NeutralSite,
            "A vs heading parses fully while preserving the scheduled neutral-site flag");
        Assert(NbaBetMotor.Application.Reviews.ReviewRules.Serialize(neutralBatch) ==
            NbaBetMotor.Application.Reviews.ReviewRules.Serialize(parser.Parse(html, neutralContext)),
            "Changing only at to vs does not change teams, scores, player facts or period coverage");
        Throws(() => parser.Parse(vsHtml.Replace("October 21, 2025", "October 22, 2025", StringComparison.Ordinal), context), "A vs heading still requires the correct date");
        Throws(() => parser.Parse(vsHtml.Replace("202510210OKC.html", "202510220OKC.html", StringComparison.Ordinal), context), "A vs heading still requires the correct canonical game");
        Throws(() => parser.Parse(vsHtml, context with { AwayBrefCode = "LAL" }), "A vs heading still requires the scheduled teams");
        foreach (var heading in new[]
        {
            "Orlando Magic vs Memphis Grizzlies Box Score, January 18, 2026",
            "Memphis Grizzlies vs Orlando Magic Box Score, January 15, 2026"
        }) Assert(parser.ClassifyGame($"<h1>{heading}</h1>") == GameTypes.RegularSeason, "London and Berlin source headings are recognized");
        foreach (var variant in new[] { html, vsHtml })
        {
            foreach (var (metadata, expectedType) in new[]
            {
                ("Preseason", GameTypes.Preseason), ("Exhibition", GameTypes.Preseason),
                ("NBA Play-In Tournament", GameTypes.PlayIn), ("NBA Cup Final", GameTypes.NbaCupFinal),
                ("In-Season Tournament Championship", GameTypes.NbaCupFinal),
                ("2025 NBA Finals Game 1", GameTypes.Playoffs), ("Western Conference First Round", GameTypes.Playoffs)
            })
            {
                var excluded = variant.Replace("<div class='scorebox_meta'></div>", $"<div class='scorebox_meta'>{metadata}</div>", StringComparison.Ordinal);
                Assert(parser.ClassifyGame(excluded) == expectedType, "Excluded game metadata takes priority over either at or vs heading");
                Throws(() => parser.Parse(excluded, context), "Neither heading bypasses excluded-game validation");
            }
            var series = variant.Replace("<div id='content'>", "<div id='content'><a href='/playoffs/2025-nba-western-conference-first-round.html'>Series</a>", StringComparison.Ordinal);
            Assert(parser.ClassifyGame(series) == GameTypes.Playoffs, "Playoff series links exclude both heading formats");
            Throws(() => parser.Parse(series, context), "A playoff series cannot be parsed as a regular-season game");
            Assert(parser.ClassifyGame(variant.Replace("<div class='scorebox_meta'></div>", "<div class='scorebox_meta'>NBA Cup Group Play</div>", StringComparison.Ordinal)) == GameTypes.RegularSeason,
                "Regular-season Cup group games remain included with either heading");
        }
        VerifySavedNeutralSiteGame(parser, "NBA_SAVED_LONDON_HTML", "202601180MEM", new(2026, 1, 18), "ORL", "MEM", 109, 126);
        VerifySavedNeutralSiteGame(parser, "NBA_SAVED_BERLIN_HTML", "202601150ORL", new(2026, 1, 15), "MEM", "ORL", 111, 118);
        Console.WriteLine($"Box-score parser verification passed: {_checks} assertions.");
    }

    // Optional local source snapshots: no live HTTP or database writes.
    private static void VerifySavedNeutralSiteGame(BoxScoreHtmlParser parser, string variable, string gameId,
        DateOnly date, string away, string home, int awayScore, int homeScore)
    {
        if (Environment.GetEnvironmentVariable(variable) is not { Length: > 0 } path) return;
        var html = File.ReadAllText(path);
        var players = parser.GetPlayers(html).Select((player, index) => (player.BrefPlayerId, Id: (long)index + 1))
            .ToDictionary(x => x.BrefPlayerId ?? throw new InvalidDataException("BRef source player identity is missing."), x => x.Id);
        var context = new BoxScoreParseContext(new Game
        {
            GameId = 7, SeasonId = 8, BrefGameId = gameId, GameDate = date,
            SourceUrl = $"https://www.basketball-reference.com/boxscores/{gameId}.html",
            GameType = GameTypes.RegularSeason, CountsTowardRegularSeason = true, NeutralSite = true
        }, 22, 21, new Dictionary<string, long> { [away] = 101, [home] = 102 }, players, away, home, awayScore, homeScore);
        Assert(parser.ClassifyGame(html) == GameTypes.RegularSeason, $"Saved {gameId} is recognized as regular season");
        var parsed = parser.Parse(html, context); GameImportValidator.Validate(RunContext(), parsed);
        Assert(parsed.Game.NeutralSite && parsed.GameScopes.Count == 5 && parsed.LineScores.Count == 8
            && parsed.TeamBoxScores.Count == 10 && parsed.PlayerBoxScores.Any(x => x.ScopeNo == 4),
            $"Saved {gameId} parses both teams, players and all four quarters");
        Console.WriteLine($"Saved neutral-site parser verification passed: {gameId}, {awayScore}-{homeScore}, full game and Q1-Q4.");
    }

    public static string Fixture(bool omitQuarter = false, bool omitAdvanced = false)
    {
        var html = new StringBuilder("<html><head><link rel='canonical' href='https://www.basketball-reference.com/boxscores/202510210OKC.html'></head><body><nav><a href='/playoffs/'>Playoffs</a></nav><div id='content'><h1>Houston Rockets at Oklahoma City Thunder Box Score, October 21, 2025</h1><div class='scorebox_meta'></div>");
        html.Append("<table id='line_score'><thead><tr><th>Scoring</th><th data-stat='1'>1</th><th data-stat='2'>2</th><th data-stat='3'>3</th><th data-stat='4'>4</th><th data-stat='OT'>OT</th><th data-stat='2OT'>2OT</th><th data-stat='T'>T</th></tr></thead><tbody>");
        html.Append(LineRow("HOU", [30, 27, 22, 25, 11, 9], 124));
        html.Append(LineRow("OKC", [27, 24, 24, 29, 11, 10], 125));
        html.Append("</tbody></table>");
        foreach (var team in new[] { "HOU", "OKC" })
        {
            var player = team == "HOU" ? "visitor01" : "homeguard01";
            html.Append("<!--").Append(BasicTable(team, "game", player)).Append("-->");
            if (!omitAdvanced) html.Append(AdvancedTable(team, player));
            foreach (var scope in new[] { "q1", "q2", "q3", "q4", "ot1", "ot2" })
            {
                if (omitQuarter && team == "HOU" && scope == "q3") continue;
                html.Append(BasicTable(team, scope, player));
            }
        }
        html.Append("<table id='four_factors'><tbody>");
        foreach (var team in new[] { "HOU", "OKC" })
            html.Append($"<tr><th><a href='/teams/{team}/2026.html'>{team}</a></th><td data-stat='pace'>92.8</td><td data-stat='efg_pct'>.500</td><td data-stat='tov_pct'>18.4</td><td data-stat='orb_pct'>37.2</td><td data-stat='ft_rate'>.278</td><td data-stat='off_rtg'>110.5</td></tr>");
        html.Append("</tbody></table><table id='box-HOU-h1-basic'><tbody><tr><td>intentionally ignored half-game tab</td></tr></tbody></table><table id='scores'><tbody><tr><th data-stat='player'><a href='/players/n/neighbor01.html'>Neighbor game player</a></th></tr></tbody></table><div><strong>Inactive:</strong> <span><a href='/teams/HOU/2026.html'>HOU</a></span> <a href='/players/v/visitor03.html'>Visitor inactive</a> <span>OKC</span> <a href='/players/h/homeguard02.html'>Home inactive</a><br><strong>Officials:</strong> Sample official</div></div></body></html>");
        return html.ToString();
    }

    public static BoxScoreParseContext Context() => new(new Game
    {
        GameId = 7,
        SeasonId = 8,
        BrefGameId = "202510210OKC",
        SourceUrl = "https://www.basketball-reference.com/boxscores/202510210OKC.html",
        GameDate = new DateOnly(2025, 10, 21),
        GameType = GameTypes.RegularSeason,
        CountsTowardRegularSeason = true
    }, 22, 21, new Dictionary<string, long> { ["HOU"] = 101, ["OKC"] = 102 },
        new Dictionary<string, long> { ["visitor01"] = 1, ["visitor02"] = 2, ["notplayed01"] = 3, ["notdress01"] = 4, ["inactive01"] = 5, ["homeguard01"] = 6, ["visitor03"] = 7, ["homeguard02"] = 8 }, "HOU", "OKC", 124, 125);
    private static ScrapeRunContext RunContext() => new(1, 8, 2026, ScrapeRunModes.Historical, "fixture-v1", null, null);
    private static string LineRow(string team, int[] periods, int total) => $"<tr><th data-stat='team'><a href='/teams/{team}/2026.html'>{team}</a></th>" +
        string.Join("", periods.Select((points, index) => $"<td data-stat='{(index < 4 ? (index + 1).ToString() : index == 4 ? "OT" : "2OT")}'>{points}</td>")) + $"<td data-stat='T'>{total}</td></tr>";
    private static string BasicTable(string team, string scope, string player)
    {
        var full = scope == "game";
        var html = new StringBuilder($"<table id='box-{team}-{scope}-basic'><tbody>");
        html.Append(BasicRow(player, full ? "48:53" : "12:00", false, team == "HOU"));
        if (team == "HOU")
        {
            html.Append("<tr class='thead'><th data-stat='player'>Reserves</th></tr>");
            html.Append(full ? BasicRow("visitor02", "0:00", false, true) : ReasonRow("visitor02", "Did Not Play"));
            html.Append(ReasonRow("notplayed01", "Did Not Play")).Append(ReasonRow("notdress01", "Did Not Dress")).Append(ReasonRow("inactive01", "Inactive"));
        }
        var periods = team == "HOU" ? new[] { 30, 27, 22, 25, 11, 9 } : new[] { 27, 24, 24, 29, 11, 10 };
        var periodIndex = full ? -1 : scope[0] == 'q' ? int.Parse(scope[1..]) - 1 : int.Parse(scope[2..]) + 3;
        html.Append("</tbody><tfoot>").Append(BasicRow("Team Totals", full ? "290" : scope[0] == 'q' ? "60" : "25", true, team == "HOU", full ? team == "HOU" ? 124 : 125 : periods[periodIndex])).Append("</tfoot></table>");
        return html.ToString();
    }
    private static string BasicRow(string id, string minutes, bool total, bool visitor, int? teamPoints = null)
    {
        var name = id == "visitor01" ? "Sample Center &amp; Guard" : id;
        var heading = total ? "Team Totals" : $"<a href='/players/{id[0]}/{id}.html'>{name}</a>";
        if (id == "visitor02") return $"<tr><th data-stat='player'>{heading}</th><td data-stat='mp'>0:00</td><td data-stat='fg'>0</td><td data-stat='fga'>0</td><td data-stat='fg3'>0</td><td data-stat='pts'>0</td><td data-stat='plus_minus'>0</td></tr>";
        return $"<tr><th data-stat='player'>{heading}</th><td data-stat='mp'>{minutes}</td><td data-stat='fg'>12</td><td data-stat='fga'>24</td><td data-stat='fg3'>0</td><td data-stat='fg3a'>8</td><td data-stat='ft'>10</td><td data-stat='fta'>11</td>" +
            (visitor && !total ? "" : "<td data-stat='orb'>4</td>") + $"<td data-stat='drb'>7</td><td data-stat='trb'>11</td><td data-stat='ast'>7</td><td data-stat='stl'>2</td><td data-stat='blk'>1</td><td data-stat='tov'>4</td><td data-stat='pf'>5</td><td data-stat='pts'>{teamPoints ?? 39}</td><td data-stat='game_score'>-2.7</td><td data-stat='plus_minus'>-9</td></tr>";
    }
    private static string ReasonRow(string id, string reason) => $"<tr><th data-stat='player'><a href='/players/{id[0]}/{id}.html'>{id}</a></th><td data-stat='reason' colspan='20'>{reason}</td></tr>";
    private static string AdvancedTable(string team, string player)
    {
        var rows = new[] { player, "Team Totals" }.Select(id =>
            $"<tr><th data-stat='player'>{(id == "Team Totals" ? id : $"<a href='/players/{id[0]}/{id}.html'>{(id == "visitor01" ? "Sample Center &amp; Guard" : id)}</a>")}</th><td data-stat='ts_pct'>1.250</td><td data-stat='efg_pct'>.500</td><td data-stat='fg3a_per_fga_pct'>.333</td><td data-stat='fta_per_fga_pct'>.320</td><td data-stat='orb_pct'>33.1</td><td data-stat='drb_pct'>25.2</td><td data-stat='trb_pct'>28.5</td><td data-stat='ast_pct'>11.1</td><td data-stat='stl_pct'>2.0</td><td data-stat='blk_pct'>1.2</td><td data-stat='tov_pct'>18.4</td><td data-stat='usg_pct'>25.4</td><td data-stat='off_rtg'>110</td><td data-stat='def_rtg'>111</td><td data-stat='bpm'>-4.3</td></tr>");
        return $"<table id='box-{team}-game-advanced'><tbody>{string.Join("", rows)}</tbody></table>";
    }
    private static void Assert(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
        _checks++;
    }
    private static void Throws(Action action, string message)
    {
        try { action(); } catch (InvalidDataException) { _checks++; return; }
        throw new InvalidOperationException(message);
    }
}

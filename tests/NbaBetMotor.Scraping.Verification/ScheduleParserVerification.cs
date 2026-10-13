using System.Globalization;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Infrastructure.Scraping.Parsing;
using NbaBetMotor.Scraping.Verification.Fixtures;

internal static class ScheduleParserVerification
{
    private static readonly Uri ScheduleUrl = new("https://www.basketball-reference.com/leagues/NBA_2026_games.html");
    private static readonly Uri PlayerUrl = new("https://www.basketball-reference.com/players/s/sengual01.html");
    private static int _checks;

    public static void Run()
    {
        var originalCulture = CultureInfo.CurrentCulture;
        var originalUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("tr-TR");
            var parser = new ScheduleHtmlParser();
            var page = parser.Parse(ScheduleParserFixtures.Schedule, ScheduleUrl, 2026);
            Assert(page.Games.Count == 7, "Comment tables parse and repeated headers and separators do not create games.");
            Assert(page.MonthUrls.Count == 2 && page.MonthUrls.All(url => url.Host == ScheduleUrl.Host),
                "Month navigation is deduplicated and restricted to the same NBA season and allowed hosts.");
            var opening = page.Games[0];
            Assert(opening.Game.BrefGameId == "202510210OKC" && opening.Game.GameId == 0 && opening.Game.SeasonId == 0,
                "The source identity is retained while database keys are assigned by the import workflow.");
            Assert(opening.AwayTeam.BrefCode == "HOU" && opening.HomeTeam.BrefCode == "OKC"
                && opening.AwayScore == 124 && opening.HomeScore == 125, "Team href identities and score columns do not depend on column order.");
            Assert(opening.Game.ScheduledStartAt == new DateTimeOffset(2025, 10, 21, 23, 30, 0, TimeSpan.Zero)
                && opening.Game.GameDate == new DateOnly(2025, 10, 21), "Eastern daylight time converts to UTC without changing the source game date.");
            Assert(page.Games[1].Game.ScheduledStartAt == new DateTimeOffset(2025, 11, 3, 0, 30, 0, TimeSpan.Zero)
                && page.Games[1].Game.GameDate == new DateOnly(2025, 11, 2), "Eastern standard time is date-aware after the DST transition.");
            Assert(opening.Game.Attendance == 18203 && opening.Game.ElapsedSeconds == 11700
                && opening.Game.OvertimeCount == 2 && opening.VenueName == "Paycom Center", "Attendance, elapsed time, overtime count, and venue metadata parse independently.");
            Assert(opening.Game.Status == GameStatuses.Final && opening.Game.CountsTowardRegularSeason,
                "Completed schedule rows remain provisional regular season candidates for box-score classification.");
            Assert(page.Games[1].Game.Status == GameStatuses.Scheduled && page.Games[1].Game.BrefGameId is null,
                "Pending games never invent box-score identities.");
            Assert(page.Games[2].Game.Status == GameStatuses.Postponed && page.Games[2].Game.ScheduledStartAt is null,
                "Postponed games keep their source date and an unknown start time.");
            Assert(page.Games[3].Game.GameType == GameTypes.NbaCupFinal && !page.Games[3].Game.CountsTowardRegularSeason
                && page.Games[3].Game.NeutralSite, "An explicitly identified cup final is excluded and a source neutral designation is retained.");
            Assert(page.Games[4].Game.GameType == GameTypes.RegularSeason,
                "Generic cup notes alone do not exclude games that count toward the regular season.");
            Assert(page.Games[5].Game.GameType == GameTypes.PlayIn && page.Games[6].Game.GameType == GameTypes.Playoffs
                && !page.Games[5].Game.CountsTowardRegularSeason && !page.Games[6].Game.CountsTowardRegularSeason,
                "Explicit play-in notes and playoff separators exclude postseason rows.");
            Assert(page.FirstPostseasonDate == new DateOnly(2026, 4, 14) && page.RegularSeasonEndDate is null,
                "Source postseason evidence is exposed without inventing a fixed regular-season cutoff.");
            Assert(parser.Parse(ScheduleParserFixtures.Schedule.Replace("NBA Cup Final", "NBA Cup Semifinal", StringComparison.Ordinal), ScheduleUrl, 2026)
                .Games[3].Game.GameType == GameTypes.RegularSeason, "Cup semifinals remain regular-season candidates.");
            Assert(parser.Parse(ScheduleParserFixtures.Schedule.Replace("2OT", "OT", StringComparison.Ordinal), ScheduleUrl, 2026)
                .Games[0].Game.OvertimeCount == 1, "Single overtime abbreviations parse without a count.");
            Assert(parser.Parse(ScheduleParserFixtures.Schedule.Replace("<tr><th colspan=\"12\">Playoffs", "<tr class=\"thead\"><th colspan=\"12\">Playoffs", StringComparison.Ordinal), ScheduleUrl, 2026)
                .Games[6].Game.GameType == GameTypes.Playoffs, "Postseason section markers remain effective when styled as table headers.");
            Assert(parser.Parse("<table id='schedule'><tbody><tr class='thead'><th data-stat='date_game'>Date</th><th data-stat='visitor_team_name'>Visitor</th><th data-stat='home_team_name'>Home</th></tr></tbody></table>", ScheduleUrl, 2026)
                .Games.Count == 0, "A table with no games remains valid and full repeated table headers are ignored.");
            Throws<InvalidDataException>(() => parser.Parse("<html><h1>Challenge</h1></html>", ScheduleUrl, 2026), "Challenge or login HTML cannot become an empty successful schedule.");
            Throws<ArgumentException>(() => parser.Parse(ScheduleParserFixtures.Schedule, ScheduleUrl, 2025), "The requested season and source URL must agree.");
            Throws<ArgumentException>(() => parser.Parse(ScheduleParserFixtures.Schedule, new Uri("https://example.org/leagues/NBA_2026_games.html"), 2026), "Foreign source pages are rejected.");
            Throws<InvalidDataException>(() => parser.Parse(ScheduleParserFixtures.Schedule.Replace("/teams/HOU/2026.html", "/teams/HOU/2025.html", StringComparison.Ordinal), ScheduleUrl, 2026), "Team links from another season are rejected.");
            Throws<InvalidDataException>(() => parser.Parse(ScheduleParserFixtures.Schedule.Replace("/boxscores/202510210OKC.html", "/boxscores/202510220OKC.html", StringComparison.Ordinal), ScheduleUrl, 2026), "A box-score identity date must agree with the schedule row.");
            Throws<InvalidDataException>(() => parser.Parse(ScheduleParserFixtures.Schedule.Replace("/boxscores/202510210OKC.html", "https://example.org/boxscores/202510210OKC.html", StringComparison.Ordinal), ScheduleUrl, 2026), "Foreign box-score links are rejected.");
            Throws<InvalidDataException>(() => parser.Parse(ScheduleParserFixtures.Schedule.Replace("7:30p", "25:30p", StringComparison.Ordinal), ScheduleUrl, 2026), "Invalid local start times are rejected.");

            var playerParser = new PlayerProfileHtmlParser();
            var player = playerParser.Parse(ScheduleParserFixtures.Player, PlayerUrl);
            Assert(player.BrefPlayerId == "sengual01" && player.FullName == "Alperen Şengün" && player.SourceUrl == PlayerUrl.AbsoluteUri,
                "Player identity comes from its canonical href and Unicode display names are preserved.");
            Assert(player.BirthDate == new DateOnly(2002, 7, 25) && player.HeightCm == 211m
                && player.ListedWeightKg == 110m && player.Shoots == ShootingHands.Right, "Player profile attributes parse invariantly under Turkish culture.");
            var optional = playerParser.Parse("<div id='meta'><h1><span>Example &amp; Player</span></h1></div>", PlayerUrl);
            Assert(optional.FullName == "Example & Player" && optional.BirthDate is null && optional.HeightCm is null
                && optional.ListedWeightKg is null && optional.Shoots is null, "Missing optional profile data stays null and HTML entities are decoded.");
            var imperial = playerParser.Parse(ScheduleParserFixtures.Player.Replace(" (211cm, 110kg)", "", StringComparison.Ordinal), PlayerUrl);
            Assert(imperial.HeightCm == 210.82m && imperial.ListedWeightKg == 110.22m, "Imperial source values convert when metric values are not provided.");
            Assert(playerParser.Parse(ScheduleParserFixtures.Player.Replace("Right", "Left", StringComparison.Ordinal), PlayerUrl).Shoots == ShootingHands.Left,
                "Left-handed profile values use database constants.");
            Throws<InvalidDataException>(() => playerParser.Parse("<h1>Challenge</h1>", PlayerUrl), "Missing player metadata cannot become a valid profile.");
            Throws<ArgumentException>(() => playerParser.Parse(ScheduleParserFixtures.Player,
                new Uri("https://www.basketball-reference.com/players/a/sengual01.html")), "The player path must agree with its identity initial.");
            Throws<ArgumentException>(() => playerParser.Parse(ScheduleParserFixtures.Player,
                new Uri("https://example.org/players/s/sengual01.html")), "Foreign player source URLs are rejected.");
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            CultureInfo.CurrentUICulture = originalUiCulture;
        }
        Console.WriteLine($"Schedule and player parser verification passed ({_checks} assertions). Synthetic fixtures only; no live source requests.");
    }

    private static void Assert(bool condition, string description)
    {
        _checks++;
        if (!condition) throw new InvalidOperationException(description);
    }

    private static void Throws<T>(Action action, string description) where T : Exception
    {
        try { action(); }
        catch (T) { _checks++; return; }
        throw new InvalidOperationException(description);
    }
}

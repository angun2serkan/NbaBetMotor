namespace NbaBetMotor.Scraping.Verification.Fixtures;

/// <summary>Synthetic source-shaped fixtures; these are not downloaded Basketball Reference pages.</summary>
internal static class ScheduleParserFixtures
{
    public const string Schedule = """
        <html><head><title>2025-26 NBA Schedule and Results</title></head><body>
        <a href="/leagues/NBA_2026_games-october.html">October</a>
        <a href="/leagues/NBA_2026_games-november.html">November</a>
        <a href="/leagues/NBA_2026_games-november.html">November duplicate</a>
        <a href="/leagues/NBA_2025_games-october.html">Wrong season</a>
        <a href="https://example.org/leagues/NBA_2026_games-march.html">Foreign host</a>
        <a href="/leagues/NBA_2026_games-notamonth.html">Not a month</a>
        <!-- <div id="all_schedule"><table id="schedule">
        <thead><tr><th data-stat="date_game">Date</th><th data-stat="game_start_time">Start (ET)</th></tr></thead>
        <tbody>
        <tr><th data-stat="date_game" csk="2025-10-21">Tue, Oct 21, 2025</th>
          <td data-stat="game_start_time">7:30p</td>
          <td data-stat="visitor_team_name"><a href="/teams/HOU/2026.html">Houston Rockets</a></td>
          <td data-stat="visitor_pts">124</td>
          <td data-stat="home_team_name"><a href="/teams/OKC/2026.html">Oklahoma City Thunder</a></td>
          <td data-stat="home_pts">125</td>
          <td data-stat="box_score_text"><a href="/boxscores/202510210OKC.html">Box Score</a></td>
          <td data-stat="overtimes">2OT</td><td data-stat="attendance">18,203</td>
          <td data-stat="game_duration">3:15</td><td data-stat="arena_name">Paycom Center</td>
          <td data-stat="game_remarks"></td></tr>
        <tr class="thead"><th data-stat="date_game">Date</th></tr>
        <tr><th data-stat="date_game" csk="2025-11-02">Sun, Nov 2, 2025</th>
          <td data-stat="game_start_time">7:30p</td>
          <td data-stat="visitor_team_name"><a href="/teams/HOU/2026.html">Houston Rockets</a></td>
          <td data-stat="visitor_pts"></td>
          <td data-stat="home_team_name"><a href="/teams/OKC/2026.html">Oklahoma City Thunder</a></td>
          <td data-stat="home_pts"></td><td data-stat="box_score_text"></td>
          <td data-stat="overtimes"></td><td data-stat="game_remarks"></td></tr>
        <tr><th data-stat="date_game">Mon, Nov 3, 2025</th><td data-stat="game_start_time">TBD</td>
          <td data-stat="visitor_team_name"><a href="/teams/HOU/2026.html">Houston Rockets</a></td>
          <td data-stat="home_team_name"><a href="/teams/OKC/2026.html">Oklahoma City Thunder</a></td>
          <td data-stat="game_remarks">Postponed</td></tr>
        <tr><th data-stat="date_game" csk="2025-12-16">Tue, Dec 16, 2025</th>
          <td data-stat="visitor_team_name"><a href="/teams/SAS/2026.html">San Antonio Spurs</a></td>
          <td data-stat="visitor_pts">113</td>
          <td data-stat="home_team_name"><a href="/teams/NYK/2026.html">New York Knicks</a></td>
          <td data-stat="home_pts">124</td>
          <td data-stat="box_score_text"><a href="/boxscores/202512160NYK.html">Box Score</a></td>
          <td data-stat="game_remarks">NBA Cup Final</td><td data-stat="game_location">N</td></tr>
        <tr><th data-stat="date_game" csk="2025-12-17">Wed, Dec 17, 2025</th>
          <td data-stat="visitor_team_name"><a href="/teams/SAS/2026.html">San Antonio Spurs</a></td>
          <td data-stat="home_team_name"><a href="/teams/NYK/2026.html">New York Knicks</a></td>
          <td data-stat="game_remarks">NBA Cup</td></tr>
        <tr><th data-stat="date_game" csk="2026-04-14">Tue, Apr 14, 2026</th>
          <td data-stat="visitor_team_name"><a href="/teams/HOU/2026.html">Houston Rockets</a></td>
          <td data-stat="home_team_name"><a href="/teams/OKC/2026.html">Oklahoma City Thunder</a></td>
          <td data-stat="game_remarks">Play-In Game</td></tr>
        <tr><th colspan="12">Playoffs</th></tr>
        <tr><th data-stat="date_game" csk="2026-04-19">Sun, Apr 19, 2026</th>
          <td data-stat="visitor_team_name"><a href="/teams/HOU/2026.html">Houston Rockets</a></td>
          <td data-stat="home_team_name"><a href="/teams/OKC/2026.html">Oklahoma City Thunder</a></td>
          <td data-stat="game_remarks"></td></tr>
        </tbody></table></div> -->
        </body></html>
        """;

    public const string Player = """
        <html><body><div id="meta"><h1><span>Alperen Şengün</span></h1>
        <p><strong>Position:</strong> Center <strong>Shoots:</strong> Right</p>
        <p><span itemprop="height">6-11</span>, <span itemprop="weight">243lb</span> (211cm, 110kg)</p>
        <p><strong>Born:</strong> <span id="necro-birth" data-birth="2002-07-25">July 25, 2002</span></p>
        </div></body></html>
        """;
}

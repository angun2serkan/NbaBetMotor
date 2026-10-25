using NbaBetMotor.Application.Players;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.Players;

public sealed partial class PlayerQueryService
{

    private static PlayerPerformanceSummary Summary(PlayerSeasonPerGameView? row) => row is null ? EmptySummary() : WithRates(new()
    {
        GamesPlayed = row.GamesPlayed ?? 0,
        GamesStarted = row.GamesStarted,
        GamesWithBasicBoxscore = row.GamesWithBasicBoxscore ?? 0,
        GamesMissingBasicBoxscore = row.GamesMissingBasicBoxscore ?? 0,
        AllBasicRowsPresent = row.AllBasicRowsPresent == true,
        SecondsPlayed = row.SecondsPlayed,
        Fgm = row.Fgm,
        Fga = row.Fga,
        Fg3m = row.Fg3m,
        Fg3a = row.Fg3a,
        Ftm = row.Ftm,
        Fta = row.Fta,
        Orb = row.Orb,
        Drb = row.Drb,
        Trb = row.Trb,
        Ast = row.Ast,
        Stl = row.Stl,
        Blk = row.Blk,
        Tov = row.Tov,
        Pf = row.Pf,
        Pts = row.Pts,
        PlusMinus = row.PlusMinus,
    });

    private static PlayerPerformanceSummary Summary(PlayerTeamSeasonTotalsView? row) => row is null ? EmptySummary() : WithRates(new()
    {
        GamesPlayed = row.GamesPlayed ?? 0,
        GamesStarted = row.GamesStarted,
        GamesWithBasicBoxscore = row.GamesWithBasicBoxscore ?? 0,
        GamesMissingBasicBoxscore = row.GamesMissingBasicBoxscore ?? 0,
        AllBasicRowsPresent = row.AllBasicRowsPresent == true,
        SecondsPlayed = row.SecondsPlayed,
        Fgm = row.Fgm,
        Fga = row.Fga,
        Fg3m = row.Fg3m,
        Fg3a = row.Fg3a,
        Ftm = row.Ftm,
        Fta = row.Fta,
        Orb = row.Orb,
        Drb = row.Drb,
        Trb = row.Trb,
        Ast = row.Ast,
        Stl = row.Stl,
        Blk = row.Blk,
        Tov = row.Tov,
        Pf = row.Pf,
        Pts = row.Pts,
        PlusMinus = row.PlusMinus,
    });

    private static PlayerPerformanceSummary Summary(PlayerGameBoxscoreView[] rows)
    {
        if (rows.Length == 0) return EmptySummary();
        return WithRates(new()
        {
            GamesPlayed = rows.Length,
            GamesStarted = rows.All(row => row.IsStarter.HasValue) ? rows.LongCount(row => row.IsStarter == true) : null,
            GamesWithBasicBoxscore = rows.LongCount(row => row.HasBasicBoxscore == true),
            GamesMissingBasicBoxscore = rows.LongCount(row => row.HasBasicBoxscore != true),
            AllBasicRowsPresent = rows.All(row => row.HasBasicBoxscore == true),
            SecondsPlayed = StrictSum(rows, row => row.SecondsPlayed),
            Fgm = StrictSum(rows, row => row.Fgm),
            Fga = StrictSum(rows, row => row.Fga),
            Fg3m = StrictSum(rows, row => row.Fg3m),
            Fg3a = StrictSum(rows, row => row.Fg3a),
            Ftm = StrictSum(rows, row => row.Ftm),
            Fta = StrictSum(rows, row => row.Fta),
            Orb = StrictSum(rows, row => row.Orb),
            Drb = StrictSum(rows, row => row.Drb),
            Trb = StrictSum(rows, row => row.Trb),
            Ast = StrictSum(rows, row => row.Ast),
            Stl = StrictSum(rows, row => row.Stl),
            Blk = StrictSum(rows, row => row.Blk),
            Tov = StrictSum(rows, row => row.Tov),
            Pf = StrictSum(rows, row => row.Pf),
            Pts = StrictSum(rows, row => row.Pts),
            PlusMinus = StrictSum(rows, row => row.PlusMinus),
        });
    }

    private static long? StrictSum(PlayerGameBoxscoreView[] rows, Func<PlayerGameBoxscoreView, int?> field) =>
        rows.All(row => field(row).HasValue) ? rows.Sum(row => (long)field(row)!.Value) : null;

    private static PlayerPerformanceSummary EmptySummary() => new() { GamesStarted = 0 };

    private static PlayerPerformanceSummary WithRates(PlayerPerformanceSummary summary) => summary with
    {
        MinutesPerGame = PerGame(summary.SecondsPlayed, summary.GamesPlayed) / 60,
        FgmPerGame = PerGame(summary.Fgm, summary.GamesPlayed),
        FgaPerGame = PerGame(summary.Fga, summary.GamesPlayed),
        Fg3mPerGame = PerGame(summary.Fg3m, summary.GamesPlayed),
        Fg3aPerGame = PerGame(summary.Fg3a, summary.GamesPlayed),
        FtmPerGame = PerGame(summary.Ftm, summary.GamesPlayed),
        FtaPerGame = PerGame(summary.Fta, summary.GamesPlayed),
        OrbPerGame = PerGame(summary.Orb, summary.GamesPlayed),
        DrbPerGame = PerGame(summary.Drb, summary.GamesPlayed),
        TrbPerGame = PerGame(summary.Trb, summary.GamesPlayed),
        AstPerGame = PerGame(summary.Ast, summary.GamesPlayed),
        StlPerGame = PerGame(summary.Stl, summary.GamesPlayed),
        BlkPerGame = PerGame(summary.Blk, summary.GamesPlayed),
        TovPerGame = PerGame(summary.Tov, summary.GamesPlayed),
        PfPerGame = PerGame(summary.Pf, summary.GamesPlayed),
        PtsPerGame = PerGame(summary.Pts, summary.GamesPlayed),
        FgPct = Ratio(summary.Fgm, summary.Fga),
        Fg3Pct = Ratio(summary.Fg3m, summary.Fg3a),
        FtPct = Ratio(summary.Ftm, summary.Fta)
    };

    private static decimal? PerGame(long? count, long gamesPlayed) =>
        count.HasValue && gamesPlayed > 0 ? (decimal)count.Value / gamesPlayed : null;
    private static decimal? Ratio(long? makes, long? attempts) =>
        makes.HasValue && attempts is > 0 ? (decimal)makes.Value / attempts.Value : null;
}


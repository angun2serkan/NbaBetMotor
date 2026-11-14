using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using NbaBetMotor.Infrastructure.H2TrendAnalysis;

public static class R05AnalysisVerification
{
    private static int checks;
    private static readonly DateOnly Start = new(2024, 1, 1);

    public static void Run()
    {
        checks = 0;
        var games = Enumerable.Range(0, 10).Select(i => Game(i, i, 10, i % 2 == 0,
            (2L, 2, 300, (int?)(i * 60)))).ToList();
        var today = Game(11, 10, 10, true, (2L, 2, 300, 60));
        games.Add(today);
        games.Add(Game(12, 10, 10, false, (2L, 2, 300, 1440)));
        games.Add(Game(13, 12, 10, false, (2L, 2, 300, 1440)));
        var analysis = new R05Analyzer(games.AsEnumerable().Reverse(), 60, 5);
        var detail = analysis.Detail(11, 2);
        var row = detail.Player;
        Check(row.RecentSeconds == 420 && row.TrendSeconds == 600 && row.ContextSeconds == 570, "Trend projection or supported same-H1 roster correction differs.");
        Check(detail.SimilarH1.DifferenceSeconds == 60 && detail.SimilarH1.Present.Games == 5 && detail.SimilarH1.Absent.Games == 5,
            "Within-player roster comparison lost counts or direction.");
        Check(detail.Windows[1].H2SlopeSeconds == 60 && detail.H2ChangeSeconds == 300 && detail.Previous5.MeanH2Seconds == 120,
            "Nonoverlapping block comparison or regression slope changed.");
        Check(detail.Windows[1].H2PlayRate == .9 && detail.Windows[1].PositiveH2MeanSeconds == 300 && detail.Timeline.Length == 10,
            "Zero-minute, missing, and conditional-on-playing durations require different denominators.");
        Check(detail.Ahead.Single() is { Present: true, H1Seconds: 0, PriorGames: 5 } && row is { Context: "present", LeaderH1Zero: true },
            "Zero-H1 leader must be counted as present.");
        var mutated = today with { Players = today.Players.Select(p => p with { H2Seconds = null }).ToArray() };
        var changed = new R05Analyzer(games.Select(g => g.GameId == 11 ? mutated : g), 60, 5);
        Check(changed.Detail(11, 2).Player == row && changed.Detail(12, 2).Player == analysis.Detail(12, 2).Player,
            "Mutating current or same-day targets affects frozen forecasts.");
        var sparse = new R05Analyzer(games, 60, 6).Detail(11, 2);
        Check(sparse.SimilarH1.DifferenceSeconds == null && sparse.Player.ContextSeconds == sparse.Player.TrendSeconds,
            "Small conditional groups must not produce a correction.");

        var trade = new List<R04Game> { Game(101, 0, 10, true, (2L, 2, 300, 1000)) };
        for (var day = 1; day <= 5; day++)
            trade.Add(Game(101+day, day, 20, true, (3L, 2, 300, 600), (4L, 2, 300, 240)));
        trade.Add(Game(108, 6, 20, true, (2L, 2, 300, 240)));
        trade.Add(Game(109, 7, 20, true, (2L, 2, 300, 120)));
        trade.Add(Game(110, 8, 10, true, (2L, 2, 300, 60)));
        var adaptation = new R05Analyzer(trade, 60, 5, 5);
        var debut = adaptation.Detail(108, 2);
        Check(debut.Player is { IsTransfer:true, TeamGameNumber:1, RecentSeconds:null, PersonalMatches:0, PeerMatches:5,
            PeerPlayerGames:10, PeerScope:"exact_position", PersonalWeight:0, BlendedSeconds:420 },
            "A transferred player's first expectation should come from comparable teammates' prior games.");
        Check(debut.Timeline.Length == 1 && !debut.Timeline[0].CurrentStint && debut.Windows.All(w => w.Games == 0),
            "Old team records should appear outside the new stint and stay out of role windows.");
        var second = adaptation.Detail(109, 2).Player;
        Check(second.PersonalMatches == 1 && second.PersonalSeconds == null && Math.Abs(second.BlendedSeconds!.Value - 390) < .001,
            "One personal observation should enter with weight 1/(1+k) while individual-only estimate is below threshold.");
        Check(adaptation.Detail(110, 2).Player is { TeamGameNumber:1, IsTransfer:true, PersonalMatches:0 },
            "Returning to an earlier team must start a fresh stint.");
        var offSeason = new R05Analyzer(trade,60,5,5,new Dictionary<long,string?> { [2]="Previous" });
        Check(offSeason.Detail(101,2).Player is { IsTransfer:true, TeamGameNumber:1 }, "Previous season team may identify the transfer, without supplying durations.");

        var zeroGames = new[] { Game(21, 0,10,true, (2L,2,0,0)), Game(22,1,10,true,(2L,2,1,800)),
            Game(23,2,10,true,(2L,2,0,null)), Game(24,3,10,true,(2L,2,0,500)) };
        var zero = new R05Analyzer(zeroGames,60,1).Detail(24,2);
        Check(zero.Player is { PersonalMatches:1, PersonalSeconds:0 } && zero.Windows[0].ValidH2 == 2
            && zero.SimilarH1.Present.Games == 1, "Exact H1 zero, missing H2 and zero H2 must remain distinct.");
        var depth = Game(70,4,10,false,(2L,3,300,120),(3L,2,300,60));
        var group = new R05Analyzer([depth],60,5).Detail(70,2);
        Check(group.Player is { MissingAhead:1, Context:"absent" } && group.Ahead.Length == 2,
            "All superior positions are needed to interpret deep rotation changes.");

        Console.WriteLine($"R05 chronological trend and transfer verification: {checks} checks passed.");
    }

    private static R04Game Game(long id, int day, long team, bool leaderPresent,
        params (long Player,int Rank,int H1,int? H2)[] players)
    {
        var date = Start.AddDays(day);
        var card = new R04SourceCard("fixture", date,null,[]);
        var leader = new R04SourcePlacement(team*100, "PG", 1);
        var placements = players.Select(p => new R04SourcePlacement(p.Player,"PG",p.Rank)).Append(leader).ToArray();
        var members = players.Select(p => new R04SourcePlayer(p.Player,"Player "+p.Player,team,false,p.H1,p.H2,
            card,[new(p.Player,"PG",p.Rank)])).ToList();
        if (leaderPresent) members.Add(new(leader.PlayerId,"First",team,true,0,700,card,[leader]));
        return new(id,2024,date,true,null,team,null,"Team "+team,null,[new(team,null,null,"manual",placements)],members.ToArray(),[]);
    }

    private static void Check(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
        checks++;
    }
}

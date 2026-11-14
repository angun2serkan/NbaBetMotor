namespace NbaBetMotor.Infrastructure.H2RoleAnalysis;

public sealed partial class R04Analyzer
{
    private sealed class Coverage
    {
        public int Covered, LowSupport, NoMatches, MissingH1, UnknownContext;
        public int Total => Covered + LowSupport + NoMatches + MissingH1 + UnknownContext;
        public void Add(string status)
        {
            switch (status)
            {
                case "supported": Covered++; break;
                case "low_support": LowSupport++; break;
                case "no_matches": NoMatches++; break;
                case "missing_h1": MissingH1++; break;
                case "unknown_context": UnknownContext++; break;
                default: throw new InvalidDataException("Unknown R04 coverage status.");
            }
        }
    }

    public IReadOnlyList<R04SeasonSummary> Summary() =>
        games.Values.Select(g => g.SeasonEndYear).Distinct().Order().Select(Summary).ToArray();

    public R04SeasonSummary Summary(int seasonEndYear)
    {
        var season = games.Values.Where(g => g.SeasonEndYear == seasonEndYear).ToArray();
        var scored = season.Where(g => g.IsScored).ToArray();
        var byRole = Roles.ToDictionary(key => key, _ => new Coverage());
        var byContext = Contexts.ToDictionary(key => key, _ => new Coverage());
        foreach (var game in scored)
        {
            foreach (var row in byGame[game.GameId])
            {
                var summary = SummaryRow(row);
                byRole[row.Role].Add(summary.Status);
                if (row.Role == "second") byContext[row.Context].Add(summary.Status);
            }
        }
        var roles = Roles.Select(role =>
        {
            var c = byRole[role];
            return new R04RoleCoverage(role, c.Total, c.Covered, c.LowSupport, c.NoMatches, c.MissingH1, c.UnknownContext);
        }).ToArray();
        var contexts = Contexts.Select(context =>
        {
            var c = byContext[context];
            return new R04ContextCoverage(context, c.Total, c.Covered, c.LowSupport, c.NoMatches, c.MissingH1, c.UnknownContext);
        }).ToArray();

        var teams = scored.SelectMany(g => teamsByGame[g.GameId]).ToArray();
        // Keep the observed totals in seconds. Never fill a missing target, rescale a clock
        // discrepancy to 120, or hide the actual distribution for a fully observed team.
        var observed = teams.Where(t => t.TotalSeconds != null).ToArray();
        var raw = new R04ObservedTotals(observed.Length, observed.Sum(t => (long)t.FirstSeconds!.Value),
            observed.Sum(t => (long)t.SecondSeconds!.Value), observed.Sum(t => (long)t.OtherSeconds!.Value),
            observed.Sum(t => (long)t.UnrankedSeconds!.Value), observed.Sum(t => (long)t.TotalSeconds!.Value),
            observed.Sum(t => (long)t.DeltaSeconds!.Value), observed.Select(t => Math.Abs(t.DeltaSeconds!.Value)).DefaultIfEmpty().Max());
        var complete = teams.Where(t => t.Status == "complete").ToArray();
        var totals = new R04TeamTotals(teams.Length, complete.Length, teams.Count(t => t.Status == "off_budget"),
            teams.Count(t => t.Status == "missing_target"), complete.Sum(t => (long)t.FirstSeconds!.Value),
            complete.Sum(t => (long)t.SecondSeconds!.Value), complete.Sum(t => (long)t.OtherSeconds!.Value),
            complete.Sum(t => (long)t.UnrankedSeconds!.Value), complete.Sum(t => (long)t.TotalSeconds!.Value), raw);
        return new(seasonEndYear, scored.Length, season.Count(g => !g.IsScored), roles.Sum(r => r.PlayerGames),
            roles.Sum(r => r.Covered), roles, contexts, totals);
    }
}

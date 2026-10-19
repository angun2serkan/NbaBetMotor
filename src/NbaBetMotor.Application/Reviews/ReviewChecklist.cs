using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Reviews;

/// <summary>Stable source issues remain visible after correction. Checks bind to the values examined.</summary>
public static class ReviewChecklist
{
    public static string Key(ReviewIssue issue) => $"{issue.Code}:{issue.TeamSeasonId}:{issue.PlayerId?.ToString() ?? "team"}:{issue.ScopeNo}:{issue.Field}:{issue.Rule ?? ""}";

    public static IReadOnlyList<ReviewChecklistItem> Build(GameImportBatch source, IReadOnlyList<ReviewIssue> initial,
        GameImportBatch draft, IReadOnlyList<ReviewCheck> checks)
    {
        var remaining = ReviewRules.Find(draft, true).Select(Key).ToHashSet(StringComparer.Ordinal);
        var confirmed = checks.Where(x => x is not null).GroupBy(x => x.Key).ToDictionary(x => x.Key, x => x.First().Evidence);
        return ReviewRules.Find(source, true).Concat(initial).Where(ReviewRules.IsApplicableIssue).DistinctBy(Key).Select(issue =>
        {
            var key = Key(issue);
            var evidence = Evidence(issue, draft);
            var resolved = !remaining.Contains(key);
            return new ReviewChecklistItem(key, issue, resolved, resolved && confirmed.GetValueOrDefault(key) == evidence, evidence);
        }).ToArray();
    }

    public static IReadOnlyList<ReviewCheck> Validate(DataReviewCase review, GameImportBatch draft,
        IReadOnlyList<ReviewCheck>? checks, bool approving)
    {
        checks ??= [];
        if (checks.Count > 10000 || checks.Any(x => x is null || string.IsNullOrEmpty(x.Key) || x.Evidence is null)
            || checks.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != checks.Count)
            throw new ReviewValidationException("Kontrol işaretleri geçersiz.");
        var source = ReviewRules.Read<GameImportBatch>(review.SourceJson);
        var items = Build(source, ReviewRules.Read<ReviewIssue[]>(review.IssuesJson), draft, []);
        var byKey = items.ToDictionary(x => x.Key);
        foreach (var check in checks)
            if (!byKey.TryGetValue(check.Key, out var item) || !item.Resolved || item.Evidence != check.Evidence)
                throw new ReviewValidationException("İlgili istatistikler değişti veya sorun çözülmedi. Kontrol işaretlerini yenileyin.");
        if (approving && checks.Count != items.Count)
            throw new ReviewValidationException("Onay için tüm maddeleri kontrol edip işaretleyin.");
        return checks;
    }

    // Canonical arrays (rather than object property order) make these value signatures portable to the UI.
    public static string Evidence(ReviewIssue issue, GameImportBatch draft)
    {
        var rows = new List<object?[]>();
        void Add(object row, string kind, long team, long? player, short scope, IEnumerable<string> fields)
        {
            foreach (var field in fields)
            {
                var property = row.GetType().GetProperty(char.ToUpperInvariant(field[0]) + field[1..]);
                rows.Add([kind, team, player, scope, field, property?.GetValue(row)]);
            }
        }
        var fields = issue.Code switch
        {
            "line_score" or "period_total" => new[] { issue.Field },
            "scoring_formula" => ["pts", "fgm", "fg3m", "ftm"],
            "shooting" when issue.Rule == "fg2" => ["fgm", "fga", "fg3m", "fg3a"],
            "shooting" => (issue.Rule ?? "fgm:fga").Split(':'),
            "player_points" => ["pts", "secondsPlayed"],
            _ => ReviewRules.Fields
        };
        bool Subject(long team, long? player, short scope) => issue.Code == "source_changed" ||
            (team == issue.TeamSeasonId && (issue.Code == "player_points" || player == issue.PlayerId)
                && (issue.Code == "period_total" || scope == issue.ScopeNo));
        foreach (var row in draft.TeamBoxScores)
            if (Subject(row.TeamSeasonId, null, row.ScopeNo)) Add(row, "team", row.TeamSeasonId, null, row.ScopeNo, fields);
        foreach (var row in draft.PlayerBoxScores)
            if (Subject(row.TeamSeasonId, row.PlayerId, row.ScopeNo)) Add(row, "player", row.TeamSeasonId, row.PlayerId, row.ScopeNo, fields);
        if (issue.Code is "line_score" or "player_points")
        {
            var expected = issue.ScopeNo == 0 ? draft.GameTeams.Single(x => x.TeamSeasonId == issue.TeamSeasonId).ReportedScore
                : draft.LineScores.Single(x => x.TeamSeasonId == issue.TeamSeasonId && x.ScopeNo == issue.ScopeNo).Pts;
            rows.Add(["line", issue.TeamSeasonId, null, issue.ScopeNo, "pts", expected]);
        }
        return "[" + string.Join(",", rows.Select(ReviewRules.Serialize).Order(StringComparer.Ordinal)) + "]";
    }
}

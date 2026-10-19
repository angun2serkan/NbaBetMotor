using NbaBetMotor.Application.Reviews;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;

internal static class TeamTurnoverReviewVerification
{
    public static void Run()
    {
        var context = new ScrapeRunContext(1, 1, 2026, "manual", "test", null, null);
        var batch = GameWorkflowVerification.CreateBatch(context, 1, 101, 102, 201, 202, 1, 0);
        int[] periods = [3, 2, 4, 3];
        foreach (var row in batch.TeamBoxScores.Where(x => x.TeamSeasonId == 101)) row.Tov = row.ScopeNo == 0 ? 14 : periods[row.ScopeNo - 1];
        foreach (var row in batch.PlayerBoxScores.Where(x => x.PlayerId == 201)) row.Tov = row.ScopeNo == 0 ? 12 : periods[row.ScopeNo - 1];
        var before = ReviewRules.Serialize(batch);
        Check(!ReviewRules.Find(batch, true).Any(x => x.Field == "tov"), "Valid unassigned team turnovers created a false issue.");
        ReviewRules.ValidateApproval(batch);
        var legacy = new ReviewIssue("period_total", 101, null, 0, "tov", 14, 12);
        Check(ReviewChecklist.Build(batch, [legacy], batch, []).Count == 0, "Legacy false issue still required a checkbox.");
        var review = new DataReviewCase { SourceJson = ReviewRules.Serialize(batch), IssuesJson = ReviewRules.Serialize(new[] { legacy }) };
        ReviewChecklist.Validate(review, batch, [], true);
        Check(ReviewRules.Serialize(batch) == before, "Team totals were changed instead of preserving source values.");
        var badPlayer = ReviewRules.Clone(batch);
        badPlayer.PlayerBoxScores.Single(x => x.PlayerId == 201 && x.ScopeNo == 1).Tov++;
        Check(ReviewRules.Find(badPlayer, true).Any(x => x.Code == "period_total" && x.PlayerId == 201 && x.Field == "tov"), "Player turnover checks were accidentally removed.");
        var badPoints = ReviewRules.Clone(batch);
        badPoints.TeamBoxScores.Single(x => x.TeamSeasonId == 101 && x.ScopeNo == 1).Pts++;
        Check(ReviewRules.Find(badPoints, true).Any(x => x.Code == "line_score"), "Line-score validation was accidentally removed.");
        Console.WriteLine("Team turnover review verification passed: true team total 14 vs player/quarter total 12 accepted unchanged, legacy false checklist removed, player and score checks retained.");
    }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}

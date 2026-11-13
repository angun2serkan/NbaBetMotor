using System.Data;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;

namespace NbaBetMotor.Infrastructure.DepthCharts;

/// <summary>Human curation is independent of imports/layouts and cannot certify chronological model eligibility.</summary>
public sealed class DepthChartReviewService(NbaDbContext db, IDepthChartService charts, TimeProvider clock) : IDepthChartReviewService
{
    public async Task<DepthChartReviewsResponse> GetSeasonAsync(short? seasonEndYear = null, CancellationToken cancellationToken = default)
    {
        // Keep the list's source/layout/review heads coherent if another request publishes a chart meanwhile.
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var eligible = from score in db.TeamBoxScores.IgnoreQueryFilters()
                       join game in db.Games on score.GameId equals game.GameId
                       where game.CountsTowardRegularSeason && score.ScopeNo == 0
                       select game.SeasonId;
        var seasons = await db.Seasons.AsNoTracking().Where(s => eligible.Contains(s.SeasonId))
            .OrderBy(s => s.EndYear).Select(s => new DepthChartReviewSeason(s.EndYear, s.Label)).ToArrayAsync(cancellationToken);
        var selected = seasonEndYear ?? seasons.FirstOrDefault(s => s.SeasonEndYear >= 2023)?.SeasonEndYear
            ?? seasons.FirstOrDefault()?.SeasonEndYear;
        if (selected is null) return new(null, seasons, new(0, 0, 0, 0, 0), []);
        if (!seasons.Any(s => s.SeasonEndYear == selected))
            throw new DepthChartReviewValidationException("Kayıtlı bir sezon seçin.");
        var page = await charts.GetTeamsAsync(selected, null, null, 1, 100, cancellationToken);
        if (page.Total > page.Items.Count)
            throw new InvalidOperationException("Season team count exceeds depth-chart workspace capacity.");
        var ids = page.Items.Select(t => t.TeamSeasonId).ToArray();
        var current = await db.TeamDepthCharts.AsNoTracking().Where(c => ids.Contains(c.TeamSeasonId))
            .ToDictionaryAsync(c => c.TeamSeasonId, cancellationToken);
        var reviews = await Latest().Where(r => ids.Contains(r.TeamSeasonId))
            .ToDictionaryAsync(r => r.TeamSeasonId, cancellationToken);
        var items = page.Items.Select(team => new DepthChartReviewTeam(team,
            Response(team.TeamSeasonId, current.GetValueOrDefault(team.TeamSeasonId), reviews.GetValueOrDefault(team.TeamSeasonId)))).ToArray();
        var summary = new DepthChartReviewSummary(items.Length, items.Count(t => t.Team.HasChart),
            items.Count(t => t.Review.Status == "reviewed"), items.Count(t => t.Review.Status == "needs_changes"),
            items.Count(t => t.Review.Status == "pending"));
        await transaction.CommitAsync(cancellationToken);
        return new(selected, seasons, summary, items);
    }

    public async Task<DepthChartReviewResponse> GetAsync(long teamSeasonId, CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        if (!await db.TeamSeasons.AnyAsync(t => t.TeamSeasonId == teamSeasonId, cancellationToken))
            throw new KeyNotFoundException("Takım/sezon bulunamadı.");
        var chart = await db.TeamDepthCharts.AsNoTracking().SingleOrDefaultAsync(c => c.TeamSeasonId == teamSeasonId, cancellationToken);
        var review = await Latest().SingleOrDefaultAsync(r => r.TeamSeasonId == teamSeasonId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Response(teamSeasonId, chart, review);
    }

    public async Task<DepthChartReviewResponse> SaveAsync(long teamSeasonId, SaveDepthChartReviewRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null || request.ExpectedSourceVersionId <= 0 || request.ExpectedRevisionId is <= 0
            || request.ExpectedReviewId is <= 0 || request.Status is not ("pending" or "needs_changes" or "reviewed")
            || request.Notes?.Length > 2000)
            throw new DepthChartReviewValidationException("Geçerli sürümler, kontrol durumu ve en fazla 2000 karakterlik not gönderin.");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // The same lock is used by layout edits and source publication. A review never modifies the chart head.
            var rows = await db.TeamDepthCharts.FromSqlInterpolated($"SELECT * FROM nba.team_depth_charts WHERE team_season_id = {teamSeasonId} FOR UPDATE")
                .AsNoTracking().ToArrayAsync(cancellationToken);
            var chart = rows.SingleOrDefault() ?? throw new KeyNotFoundException("Kontrol edilecek depth chart bulunamadı.");
            var latest = await Latest().SingleOrDefaultAsync(r => r.TeamSeasonId == teamSeasonId, cancellationToken);
            if (chart.CurrentVersionId != request.ExpectedSourceVersionId || chart.CurrentLayoutRevisionId != request.ExpectedRevisionId
                || latest?.ReviewId != request.ExpectedReviewId)
                throw new DepthChartReviewConflictException("Depth chart veya kontrol kaydı değişti. Güncel düzeni ve kontrol durumunu yükleyip tekrar inceleyin.");
            var review = new TeamDepthChartReview
            {
                TeamSeasonId = teamSeasonId, SourceVersionId = chart.CurrentVersionId, LayoutRevisionId = chart.CurrentLayoutRevisionId,
                Status = request.Status, Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(), CreatedAt = clock.GetUtcNow()
            };
            db.TeamDepthChartReviews.Add(review);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Response(teamSeasonId, chart, review);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw;
        }
    }

    private IQueryable<TeamDepthChartReview> Latest() => db.TeamDepthChartReviews.AsNoTracking()
        .Where(review => !db.TeamDepthChartReviews.Any(newer => newer.TeamSeasonId == review.TeamSeasonId && newer.ReviewId > review.ReviewId));

    private static DepthChartReviewResponse Response(long teamId, TeamDepthChart? chart, TeamDepthChartReview? review)
    {
        var stale = review is not null && (chart is null || review.SourceVersionId != chart.CurrentVersionId
            || review.LayoutRevisionId != chart.CurrentLayoutRevisionId);
        return new(teamId, chart?.CurrentVersionId, chart?.CurrentLayoutRevisionId, review?.ReviewId,
            review is null || stale ? "pending" : review.Status, review?.Status, stale,
            review?.Status == "reviewed" ? review.CreatedAt : null, review?.Notes, review?.CreatedAt);
    }
}

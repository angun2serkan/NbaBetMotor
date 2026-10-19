using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Reviews;

/// <summary>Review business rules, independent of HTTP and EF Core.</summary>
public sealed class DataReviewService(IDataReviewRepository reviews, IUnitOfWork unitOfWork,
    IGameImportWriter writer, ITeamSeasonRepository teams, IPlayerRepository players) : IDataReviewService
{
    public async Task<ReviewPage> ListAsync(ReviewFilter filter, CancellationToken ct = default)
    {
        if (filter.Page is < 1 or > 100000 || filter.PageSize is < 1 or > 100 || filter.SeasonEndYear is < 1947 or > 9999
            || filter.FromDate > filter.ToDate || filter.Team?.Length > 100 || filter.Status is not (null or "" or "pending" or "draft" or "approved"))
            throw new ReviewValidationException("İnceleme filtreleri geçersiz.");
        var page = await reviews.ListAsync(filter, ct); var items = new List<ReviewSummary>();
        foreach (var item in page.Items) items.Add(await Summary(item, ct));
        return new(items, page.Total, filter.Page, filter.PageSize);
    }
    public async Task<ReviewDetail> GetAsync(long id, CancellationToken ct = default)
    {
        var review = await Require(id, ct); var source = ReviewRules.Read<GameImportBatch>(review.SourceJson);
        var edits = ReviewRules.Read<ReviewEdit[]>(review.DraftJson); var draft = ReviewRules.Apply(source, edits);
        var teamNames = new Dictionary<long, string>(); var playerNames = new Dictionary<long, string>();
        foreach (var team in source.GameTeams) teamNames[team.TeamSeasonId] = (await teams.GetByIdAsync(team.TeamSeasonId, ct))?.Name ?? team.TeamSeasonId.ToString();
        foreach (var player in source.GamePlayers) playerNames[player.PlayerId] = (await players.GetByIdAsync(player.PlayerId, ct))?.FullName ?? player.PlayerId.ToString();
        return new(await Summary(review, ct), review.SourceSnapshotId, source, draft, edits,
            ReviewRules.Read<ReviewIssue[]>(review.IssuesJson).Where(ReviewRules.IsApplicableIssue).ToArray(), ReviewRules.Find(draft, true), teamNames, playerNames,
            review.Reason, review.Reviewer, await reviews.HistoryAsync(review.GameId, ct),
            ReviewChecklist.Build(source, ReviewRules.Read<ReviewIssue[]>(review.IssuesJson), draft,
                ReviewRules.Read<ReviewCheck[]>(review.ConfirmedChecksJson)));
    }
    public async Task SaveDraftAsync(long id, ReviewRequest request, CancellationToken ct = default)
    {
        ValidateRequest(request, false); var initial = await Require(id, ct);
        await unitOfWork.ExecuteAsync(async token =>
        {
            await reviews.LockGameAsync(initial.GameId, token); var review = await Require(id, token); EnsureEditable(review, request.Version);
            var draft = ReviewRules.Apply(ReviewRules.Read<GameImportBatch>(review.SourceJson), request.Edits);
            review.ConfirmedChecksJson = ReviewRules.Serialize(ReviewChecklist.Validate(review, draft, request.Checks, false));
            review.DraftJson = ReviewRules.Serialize(request.Edits); review.Reason = request.Reason.Trim(); review.Reviewer = request.Reviewer.Trim();
            review.Status = "draft"; review.Version++; review.UpdatedAt = DateTimeOffset.UtcNow; await reviews.SaveAsync(review, token);
        }, ct);
    }
    public async Task ResetDraftAsync(long id, int version, CancellationToken ct = default)
    {
        var initial = await Require(id, ct);
        await unitOfWork.ExecuteAsync(async token =>
        {
            await reviews.LockGameAsync(initial.GameId, token);
            var review = await Require(id, token); EnsureEditable(review, version);
            review.DraftJson = "[]"; review.ConfirmedChecksJson = "[]";
            review.Reason = ""; review.Reviewer = ""; review.Status = "pending";
            review.Version++; review.UpdatedAt = DateTimeOffset.UtcNow;
            // Keep immutable source, approval history and KeepsApprovedData unchanged.
            await reviews.SaveAsync(review, token);
        }, ct);
    }
    public async Task ApproveAsync(long id, ReviewRequest request, CancellationToken ct = default)
    {
        ValidateRequest(request, true); var review = await Require(id, ct); EnsureEditable(review, request.Version);
        var batch = ReviewRules.ForApproval(ReviewRules.Read<GameImportBatch>(review.SourceJson), request.Edits);
        ReviewRules.ValidateApproval(batch);
        ReviewChecklist.Validate(review, batch, request.Checks, true);
        batch.ReviewApproval = new(id, request); await writer.SaveAsync(batch, ct);
    }
    public async Task<long> ReopenAsync(long id, int version, CancellationToken ct = default)
    {
        var initial = await Require(id, ct); var nextId = 0L;
        await unitOfWork.ExecuteAsync(async token =>
        {
            await reviews.LockGameAsync(initial.GameId, token); var previous = await Require(id, token);
            if (!previous.IsCurrent || previous.Version != version || previous.Status != "approved") throw new ReviewConflictException("İnceleme değişti. Listeyi yenileyin.");
            previous.IsCurrent = false; await reviews.SaveAsync(previous, token);
            var next = new DataReviewCase
            {
                GameId = previous.GameId,
                SourceSnapshotId = previous.SourceSnapshotId,
                SourceFingerprint = previous.SourceFingerprint,
                SourceJson = previous.SourceJson,
                DraftJson = previous.DraftJson,
                IssuesJson = previous.IssuesJson,
                Status = "draft",
                KeepsApprovedData = true,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow
            };
            await reviews.SaveAsync(next, token); nextId = next.ReviewId;
        }, ct); return nextId;
    }
    private async Task<DataReviewCase> Require(long id, CancellationToken ct) => await reviews.GetAsync(id, ct) ?? throw new KeyNotFoundException("İnceleme bulunamadı.");
    private async Task<ReviewSummary> Summary(DataReviewCase review, CancellationToken ct)
    {
        var batch = ReviewRules.Read<GameImportBatch>(review.SourceJson); var away = batch.GameTeams.Single(x => x.Side == "away"); var home = batch.GameTeams.Single(x => x.Side == "home");
        return new(review.ReviewId, review.GameId, batch.Game.BrefGameId, batch.Game.GameDate,
            (await teams.GetByIdAsync(away.TeamSeasonId, ct))?.Name ?? "", (await teams.GetByIdAsync(home.TeamSeasonId, ct))?.Name ?? "",
            away.ReportedScore, home.ReportedScore, review.Status, review.Version, review.IsCurrent);
    }
    internal static void EnsureEditable(DataReviewCase review, int version)
    {
        if (!review.IsCurrent || review.Version != version || review.Status is not ("pending" or "draft"))
            throw new ReviewConflictException("İnceleme değişti veya onaylandı. Güncel kaydı açın.");
    }
    internal static void ValidateRequest(ReviewRequest request, bool approving)
    {
        if (request is null || request.Edits is null || request.Reason is null || request.Reviewer is null
            || request.Reason.Length > 2000 || request.Reviewer.Length > 200 || (approving && (string.IsNullOrWhiteSpace(request.Reason) || string.IsNullOrWhiteSpace(request.Reviewer))))
            throw new ReviewValidationException("Onay için açıklama ve onaylayan adı gereklidir.");
    }
}

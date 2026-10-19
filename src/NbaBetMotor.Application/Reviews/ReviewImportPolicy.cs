using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Reviews;

/// <summary>Called inside the import transaction after acquiring its game advisory lock.</summary>
public sealed class ReviewImportPolicy(IDataReviewRepository reviews) : IReviewImportPolicy
{
    public async Task<ReviewImportDecision> PrepareAsync(GameImportBatch batch, CancellationToken ct)
    {
        if (batch.ReviewApproval is { } approval)
        {
            DataReviewService.ValidateRequest(approval.Request, true);
            var review = await reviews.GetAsync(approval.ReviewId, ct) ?? throw new KeyNotFoundException("İnceleme bulunamadı.");
            DataReviewService.EnsureEditable(review, approval.Request.Version);
            if (review.GameId != batch.Game.GameId) throw new ReviewConflictException("Maç kimliği değişti.");
            var validated = ReviewRules.ForApproval(ReviewRules.Read<GameImportBatch>(review.SourceJson), approval.Request.Edits);
            ReviewRules.ValidateApproval(validated);
            review.ConfirmedChecksJson = ReviewRules.Serialize(ReviewChecklist.Validate(review, validated, approval.Request.Checks, true));
            if (batch.SourceSnapshotId != review.SourceSnapshotId || ReviewRules.Fingerprint(batch) != ReviewRules.Fingerprint(validated))
                throw new ReviewConflictException("Onaylanacak veriler taslaktan farklı.");
            review.Status = "approved"; review.DraftJson = ReviewRules.Serialize(approval.Request.Edits); review.Reason = approval.Request.Reason.Trim();
            review.Reviewer = approval.Request.Reviewer.Trim(); review.Version++; review.UpdatedAt = DateTimeOffset.UtcNow; review.ApprovedAt = review.UpdatedAt;
            await reviews.SaveAsync(review, ct);
            await reviews.AddChangeAsync(new DataReviewChange
            {
                ReviewId = review.ReviewId,
                Version = review.Version,
                ConfirmedChecksJson = review.ConfirmedChecksJson,
                ChangesJson = ReviewRules.Serialize(ReviewRules.Changes(ReviewRules.Read<GameImportBatch>(review.SourceJson), approval.Request.Edits)),
                Reason = review.Reason,
                Reviewer = review.Reviewer,
                ApprovedAt = review.UpdatedAt
            }, ct);
            return ReviewImportDecision.Save;
        }
        var current = await reviews.GetCurrentAsync(batch.Game.GameId, ct); var fingerprint = ReviewRules.Fingerprint(batch);
        if (current is not null && current.SourceFingerprint == fingerprint) return ReviewImportDecision.KeepExisting;
        var issues = ReviewRules.Find(batch);
        if (current is null && issues.Count == 0) return ReviewImportDecision.Save;
        if (current is not null)
        {
            current.IsCurrent = false; if (current.Status != "approved") current.Status = "superseded";
            current.Version++; current.UpdatedAt = DateTimeOffset.UtcNow; await reviews.SaveAsync(current, ct);
            if (issues.Count == 0) issues = [new("source_changed", 0, null, 0, "", null, null)];
        }
        await reviews.SaveAsync(new DataReviewCase
        {
            GameId = batch.Game.GameId,
            SourceSnapshotId = batch.SourceSnapshotId,
            SourceFingerprint = fingerprint,
            SourceJson = ReviewRules.Serialize(batch),
            IssuesJson = ReviewRules.Serialize(issues),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        }, ct);
        return ReviewImportDecision.Quarantine;
    }
}

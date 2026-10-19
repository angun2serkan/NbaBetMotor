namespace NbaBetMotor.Application.Reviews;

public interface IDataReviewService
{
    Task<ReviewPage> ListAsync(ReviewFilter filter, CancellationToken ct = default);
    Task<ReviewDetail> GetAsync(long id, CancellationToken ct = default);
    Task SaveDraftAsync(long id, ReviewRequest request, CancellationToken ct = default);
    Task ResetDraftAsync(long id, int version, CancellationToken ct = default);
    Task ApproveAsync(long id, ReviewRequest request, CancellationToken ct = default);
    Task<long> ReopenAsync(long id, int version, CancellationToken ct = default);
}
public interface IReviewImportPolicy
{
    Task<ReviewImportDecision> PrepareAsync(NbaBetMotor.Application.Scraping.GameImportBatch batch, CancellationToken ct);
}

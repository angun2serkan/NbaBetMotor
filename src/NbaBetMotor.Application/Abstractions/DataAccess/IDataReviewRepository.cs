using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Application.Reviews;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IDataReviewRepository
{
    Task<DataReviewCase?> GetAsync(long id, CancellationToken ct);
    Task<DataReviewCase?> GetCurrentAsync(long gameId, CancellationToken ct);
    Task<(IReadOnlyList<DataReviewCase> Items, int Total)> ListAsync(ReviewFilter filter, CancellationToken ct);
    Task<IReadOnlyList<DataReviewChange>> HistoryAsync(long gameId, CancellationToken ct);
    Task LockGameAsync(long gameId, CancellationToken ct);
    Task SaveAsync(DataReviewCase review, CancellationToken ct);
    Task AddChangeAsync(DataReviewChange change, CancellationToken ct);
}

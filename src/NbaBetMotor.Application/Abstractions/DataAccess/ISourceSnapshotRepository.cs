using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

/// <summary>Stores immutable source evidence; a correction creates a new snapshot.</summary>
public interface ISourceSnapshotRepository
{
    Task<SourceSnapshot?> GetByIdAsync(long snapshotId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SourceSnapshot>> GetByRunAsync(long runId, CancellationToken cancellationToken = default);

    /// <summary>Inserts a snapshot; the database assigns SnapshotId and FetchedAt.</summary>
    Task<SourceSnapshot> AddAsync(SourceSnapshot snapshot, CancellationToken cancellationToken = default);
}

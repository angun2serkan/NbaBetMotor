using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IScrapeRunRepository
{
    Task<ScrapeRun?> GetByIdAsync(long runId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScrapeRun>> GetRunningAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScrapeRun>> GetRunningByJobTypeAsync(string jobType, CancellationToken cancellationToken = default);

    /// <summary>Explicitly reads both job types for the shared worker's restart recovery.</summary>
    Task<IReadOnlyList<ScrapeRun>> GetAllRunningAsync(CancellationToken cancellationToken = default);

    /// <summary>Lists recent runs from newest to oldest; limit must be positive.</summary>
    Task<IReadOnlyList<ScrapeRun>> GetRecentAsync(int limit = 100, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ScrapeRun>> GetRecentByJobTypeAsync(string jobType, int limit = 100, CancellationToken cancellationToken = default);

    /// <summary>Inserts a run; the database assigns RunId and StartedAt.</summary>
    Task<ScrapeRun> AddAsync(ScrapeRun run, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates by RunId, preserving StartedAt. Null FinishedAt or ErrorText clears that value.
    /// Throws KeyNotFoundException when absent.
    /// </summary>
    Task<ScrapeRun> UpdateAsync(ScrapeRun run, CancellationToken cancellationToken = default);
}

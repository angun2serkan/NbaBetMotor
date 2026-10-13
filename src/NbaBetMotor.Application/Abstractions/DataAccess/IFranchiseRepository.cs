using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IFranchiseRepository
{
    Task<IReadOnlyList<Franchise>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<Franchise?> GetByIdAsync(long franchiseId, CancellationToken cancellationToken = default);

    /// <summary>Inserts a franchise with a database-assigned identity; names are not unique.</summary>
    Task<Franchise> AddAsync(Franchise franchise, CancellationToken cancellationToken = default);

    /// <summary>Updates by FranchiseId; throws KeyNotFoundException when absent.</summary>
    Task<Franchise> UpdateAsync(Franchise franchise, CancellationToken cancellationToken = default);
}

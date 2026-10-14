using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class FranchiseRepository : PostgresRepository, IFranchiseRepository
{
    public FranchiseRepository(PostgresSession session) : base(session)
    {
    }

    public Task<IReadOnlyList<Franchise>> GetAllAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(Db.Franchises.OrderBy(x => x.Name).ThenBy(x => x.FranchiseId), cancellationToken);
    public Task<Franchise?> GetByIdAsync(long franchiseId, CancellationToken cancellationToken = default) =>
        Db.Franchises.SingleOrDefaultAsync(x => x.FranchiseId == franchiseId, cancellationToken);
    public Task<Franchise> AddAsync(Franchise franchise, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(franchise);
        ArgumentException.ThrowIfNullOrWhiteSpace(franchise.Name);
        return InsertAsync(new Franchise { Name = franchise.Name }, cancellationToken);
    }
    public async Task<Franchise> UpdateAsync(Franchise franchise, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(franchise);
        ArgumentException.ThrowIfNullOrWhiteSpace(franchise.Name);
        var stored = await Db.Franchises.AsTracking().SingleOrDefaultAsync(x => x.FranchiseId == franchise.FranchiseId, cancellationToken)
            ?? throw new KeyNotFoundException($"Franchise {franchise.FranchiseId} was not found.");
        stored.Name = franchise.Name;
        try
        {
            await SaveChangesAsync(cancellationToken);
            return stored;
        }
        finally { Db.ChangeTracker.Clear(); }
    }
}

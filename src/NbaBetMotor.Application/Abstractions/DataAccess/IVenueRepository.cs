using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Application.Abstractions.DataAccess;

public interface IVenueRepository
{
    Task<IReadOnlyList<Venue>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<Venue?> GetByIdAsync(long venueId, CancellationToken cancellationToken = default);

    /// <summary>Inserts a venue with a database-assigned identity; names are not unique.</summary>
    Task<Venue> AddAsync(Venue venue, CancellationToken cancellationToken = default);

    /// <summary>Updates by VenueId; null metadata clears values. Throws KeyNotFoundException when absent.</summary>
    Task<Venue> UpdateAsync(Venue venue, CancellationToken cancellationToken = default);
}

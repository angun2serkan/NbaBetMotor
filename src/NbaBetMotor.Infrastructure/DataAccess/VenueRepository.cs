using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class VenueRepository : PostgresRepository, IVenueRepository
{
    public VenueRepository(PostgresSession session) : base(session)
    {
    }

    public Task<IReadOnlyList<Venue>> GetAllAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(Db.Venues.OrderBy(x => x.Name).ThenBy(x => x.VenueId), cancellationToken);
    public Task<Venue?> GetByIdAsync(long venueId, CancellationToken cancellationToken = default) =>
        Db.Venues.SingleOrDefaultAsync(x => x.VenueId == venueId, cancellationToken);
    public Task<Venue> AddAsync(Venue venue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(venue);
        ArgumentException.ThrowIfNullOrWhiteSpace(venue.Name);
        return InsertAsync(new Venue { Name = venue.Name, City = venue.City, CountryCode = venue.CountryCode, TimezoneName = venue.TimezoneName }, cancellationToken);
    }
    public async Task<Venue> UpdateAsync(Venue venue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(venue);
        ArgumentException.ThrowIfNullOrWhiteSpace(venue.Name);
        var stored = await Db.Venues.AsTracking().SingleOrDefaultAsync(x => x.VenueId == venue.VenueId, cancellationToken)
            ?? throw new KeyNotFoundException($"Venue {venue.VenueId} was not found.");
        stored.Name = venue.Name;
        stored.City = venue.City;
        stored.CountryCode = venue.CountryCode;
        stored.TimezoneName = venue.TimezoneName;
        try
        {
            await SaveChangesAsync(cancellationToken);
            return stored;
        }
        finally { Db.ChangeTracker.Clear(); }
    }
}

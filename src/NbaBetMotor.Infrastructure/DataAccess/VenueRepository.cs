using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class VenueRepository : PostgresRepository, IVenueRepository
{
    public VenueRepository(PostgresSession session) : base(session)
    {
    }

    public Task<IReadOnlyList<Venue>> GetAllAsync(CancellationToken cancellationToken = default) =>
        QueryAsync(
            """
            SELECT venue_id, name, city, country_code, timezone_name
            FROM nba.venues
            ORDER BY name, venue_id;
            """,
            Map, cancellationToken);

    public Task<Venue?> GetByIdAsync(long venueId, CancellationToken cancellationToken = default) =>
        QuerySingleAsync(
            """
            SELECT venue_id, name, city, country_code, timezone_name
            FROM nba.venues
            WHERE venue_id = $1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, venueId));

    public Task<Venue> AddAsync(Venue venue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(venue);
        ArgumentException.ThrowIfNullOrWhiteSpace(venue.Name);

        return SaveAsync(
            """
            INSERT INTO nba.venues (name, city, country_code, timezone_name)
            VALUES ($1, $2, $3, $4)
            RETURNING venue_id, name, city, country_code, timezone_name;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Text, venue.Name),
            Parameter(NpgsqlDbType.Text, venue.City),
            Parameter(NpgsqlDbType.Char, venue.CountryCode),
            Parameter(NpgsqlDbType.Text, venue.TimezoneName));
    }

    public async Task<Venue> UpdateAsync(Venue venue, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(venue);
        ArgumentException.ThrowIfNullOrWhiteSpace(venue.Name);

        return await QuerySingleAsync(
            """
            UPDATE nba.venues
            SET name = $2, city = $3, country_code = $4, timezone_name = $5
            WHERE venue_id = $1
            RETURNING venue_id, name, city, country_code, timezone_name;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, venue.VenueId),
            Parameter(NpgsqlDbType.Text, venue.Name),
            Parameter(NpgsqlDbType.Text, venue.City),
            Parameter(NpgsqlDbType.Char, venue.CountryCode),
            Parameter(NpgsqlDbType.Text, venue.TimezoneName))
            ?? throw new KeyNotFoundException($"Venue {venue.VenueId} was not found.");
    }

    private static Venue Map(NpgsqlDataReader reader) => new()
    {
        VenueId = reader.GetInt64(0),
        Name = reader.GetString(1),
        City = ReadNullableString(reader, 2),
        CountryCode = ReadNullableString(reader, 3),
        TimezoneName = ReadNullableString(reader, 4)
    };
}

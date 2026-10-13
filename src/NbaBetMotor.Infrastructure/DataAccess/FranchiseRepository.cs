using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class FranchiseRepository : PostgresRepository, IFranchiseRepository
{
    public FranchiseRepository(PostgresSession session) : base(session)
    {
    }

    public Task<IReadOnlyList<Franchise>> GetAllAsync(CancellationToken cancellationToken = default) =>
        QueryAsync(
            """
            SELECT franchise_id, name
            FROM nba.franchises
            ORDER BY name, franchise_id;
            """,
            Map, cancellationToken);

    public Task<Franchise?> GetByIdAsync(long franchiseId, CancellationToken cancellationToken = default) =>
        QuerySingleAsync(
            """
            SELECT franchise_id, name
            FROM nba.franchises
            WHERE franchise_id = $1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, franchiseId));

    public Task<Franchise> AddAsync(Franchise franchise, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(franchise);
        ArgumentException.ThrowIfNullOrWhiteSpace(franchise.Name);

        return SaveAsync(
            """
            INSERT INTO nba.franchises (name)
            VALUES ($1)
            RETURNING franchise_id, name;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Text, franchise.Name));
    }

    public async Task<Franchise> UpdateAsync(Franchise franchise, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(franchise);
        ArgumentException.ThrowIfNullOrWhiteSpace(franchise.Name);

        return await QuerySingleAsync(
            """
            UPDATE nba.franchises
            SET name = $2
            WHERE franchise_id = $1
            RETURNING franchise_id, name;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, franchise.FranchiseId),
            Parameter(NpgsqlDbType.Text, franchise.Name))
            ?? throw new KeyNotFoundException($"Franchise {franchise.FranchiseId} was not found.");
    }

    private static Franchise Map(NpgsqlDataReader reader) => new()
    {
        FranchiseId = reader.GetInt64(0),
        Name = reader.GetString(1)
    };
}

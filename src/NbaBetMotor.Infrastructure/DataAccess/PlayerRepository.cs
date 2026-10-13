using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class PlayerRepository : PostgresRepository, IPlayerRepository
{
    public PlayerRepository(PostgresSession session) : base(session)
    {
    }

    public Task<IReadOnlyList<Player>> GetAllAsync(CancellationToken cancellationToken = default) =>
        QueryAsync(
            """
            SELECT player_id, bref_player_id, full_name, birth_date,
                   height_cm, listed_weight_kg, shoots, source_url
            FROM nba.players
            ORDER BY full_name, player_id;
            """,
            Map, cancellationToken);

    public Task<Player?> GetByIdAsync(long playerId, CancellationToken cancellationToken = default) =>
        QuerySingleAsync(
            """
            SELECT player_id, bref_player_id, full_name, birth_date,
                   height_cm, listed_weight_kg, shoots, source_url
            FROM nba.players
            WHERE player_id = $1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, playerId));

    public Task<Player?> GetByBrefIdAsync(string brefPlayerId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brefPlayerId);

        return QuerySingleAsync(
            """
            SELECT player_id, bref_player_id, full_name, birth_date,
                   height_cm, listed_weight_kg, shoots, source_url
            FROM nba.players
            WHERE bref_player_id = $1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Text, brefPlayerId));
    }

    public Task<Player> UpsertAsync(Player player, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentException.ThrowIfNullOrWhiteSpace(player.BrefPlayerId);
        ArgumentException.ThrowIfNullOrWhiteSpace(player.FullName);

        return SaveAsync(
            """
            INSERT INTO nba.players AS existing
                (bref_player_id, full_name, birth_date, height_cm, listed_weight_kg, shoots, source_url)
            VALUES ($1, $2, $3, $4, $5, $6, $7)
            ON CONFLICT (bref_player_id) DO UPDATE SET
                full_name = EXCLUDED.full_name,
                birth_date = COALESCE(EXCLUDED.birth_date, existing.birth_date),
                height_cm = COALESCE(EXCLUDED.height_cm, existing.height_cm),
                listed_weight_kg = COALESCE(EXCLUDED.listed_weight_kg, existing.listed_weight_kg),
                shoots = COALESCE(EXCLUDED.shoots, existing.shoots),
                source_url = COALESCE(EXCLUDED.source_url, existing.source_url)
            RETURNING player_id, bref_player_id, full_name, birth_date,
                      height_cm, listed_weight_kg, shoots, source_url;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Text, player.BrefPlayerId),
            Parameter(NpgsqlDbType.Text, player.FullName),
            Parameter(NpgsqlDbType.Date, player.BirthDate),
            Parameter(NpgsqlDbType.Numeric, player.HeightCm),
            Parameter(NpgsqlDbType.Numeric, player.ListedWeightKg),
            Parameter(NpgsqlDbType.Text, player.Shoots),
            Parameter(NpgsqlDbType.Text, player.SourceUrl));
    }

    private static Player Map(NpgsqlDataReader reader) => new()
    {
        PlayerId = reader.GetInt64(0),
        BrefPlayerId = reader.GetString(1),
        FullName = reader.GetString(2),
        BirthDate = ReadNullable<DateOnly>(reader, 3),
        HeightCm = ReadNullable<decimal>(reader, 4),
        ListedWeightKg = ReadNullable<decimal>(reader, 5),
        Shoots = ReadNullableString(reader, 6),
        SourceUrl = ReadNullableString(reader, 7)
    };
}

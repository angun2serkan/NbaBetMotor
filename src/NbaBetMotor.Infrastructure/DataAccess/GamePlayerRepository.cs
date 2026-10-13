using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class GamePlayerRepository : PostgresRepository, IGamePlayerRepository
{
    private const string Columns = "game_id, player_id, team_season_id, participation_status, status_raw, is_starter";

    public GamePlayerRepository(PostgresSession session) : base(session)
    {
    }

    public Task<GamePlayer?> GetAsync(long gameId, long playerId, CancellationToken cancellationToken = default) =>
        QuerySingleAsync($"SELECT {Columns} FROM nba.game_players WHERE game_id = $1 AND player_id = $2;",
            MapGamePlayer, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameId), Parameter(NpgsqlDbType.Bigint, playerId));

    public Task<IReadOnlyList<GamePlayer>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default) =>
        QueryAsync($"SELECT {Columns} FROM nba.game_players WHERE game_id = $1 ORDER BY team_season_id, player_id;",
            MapGamePlayer, cancellationToken, Parameter(NpgsqlDbType.Bigint, gameId));

    public Task<GamePlayer> UpsertAsync(GamePlayer gamePlayer, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gamePlayer);
        return SaveAsync($"""
            INSERT INTO nba.game_players AS existing
                (game_id, player_id, team_season_id, participation_status, status_raw, is_starter)
            VALUES ($1, $2, $3, $4, $5, $6)
            ON CONFLICT (game_id, player_id) DO UPDATE SET
                team_season_id = EXCLUDED.team_season_id,
                participation_status = EXCLUDED.participation_status,
                status_raw = COALESCE(EXCLUDED.status_raw, existing.status_raw),
                is_starter = COALESCE(EXCLUDED.is_starter, existing.is_starter)
            RETURNING {Columns};
            """, MapGamePlayer, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gamePlayer.GameId),
            Parameter(NpgsqlDbType.Bigint, gamePlayer.PlayerId),
            Parameter(NpgsqlDbType.Bigint, gamePlayer.TeamSeasonId),
            Parameter(NpgsqlDbType.Text, gamePlayer.ParticipationStatus),
            Parameter(NpgsqlDbType.Text, gamePlayer.StatusRaw),
            Parameter(NpgsqlDbType.Boolean, gamePlayer.IsStarter));
    }

    private static GamePlayer MapGamePlayer(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        PlayerId = reader.GetInt64(1),
        TeamSeasonId = reader.GetInt64(2),
        ParticipationStatus = reader.GetString(3),
        StatusRaw = ReadNullableString(reader, 4),
        IsStarter = ReadNullable<bool>(reader, 5)
    };
}

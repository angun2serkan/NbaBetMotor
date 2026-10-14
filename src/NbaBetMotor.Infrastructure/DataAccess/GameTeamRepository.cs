using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class GameTeamRepository : PostgresRepository, IGameTeamRepository
{
    private const string Columns = "game_id, season_id, team_season_id, side, reported_score, schedule_snapshot_id";

    public GameTeamRepository(PostgresSession session) : base(session)
    {
    }

    public Task<GameTeam?> GetAsync(long gameId, long teamSeasonId, CancellationToken cancellationToken = default) =>
        Db.GameTeams.SingleOrDefaultAsync(x => x.GameId == gameId && x.TeamSeasonId == teamSeasonId, cancellationToken);

    public Task<IReadOnlyList<GameTeam>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default) =>
        ReadAsync(Db.GameTeams.Where(x => x.GameId == gameId).OrderBy(x => x.Side).ThenBy(x => x.TeamSeasonId), cancellationToken);

    public Task<GameTeam> UpsertAsync(GameTeam gameTeam, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gameTeam);
        return SaveAsync($"""
            INSERT INTO nba.game_teams AS existing
                (game_id, season_id, team_season_id, side, reported_score, schedule_snapshot_id)
            VALUES ($1, $2, $3, $4, $5, $6)
            ON CONFLICT (game_id, team_season_id) DO UPDATE SET
                season_id = EXCLUDED.season_id,
                side = EXCLUDED.side,
                reported_score = COALESCE(EXCLUDED.reported_score, existing.reported_score),
                schedule_snapshot_id = COALESCE(EXCLUDED.schedule_snapshot_id, existing.schedule_snapshot_id)
            RETURNING {Columns};
            """, MapGameTeam, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, gameTeam.GameId),
            Parameter(NpgsqlDbType.Bigint, gameTeam.SeasonId),
            Parameter(NpgsqlDbType.Bigint, gameTeam.TeamSeasonId),
            Parameter(NpgsqlDbType.Text, gameTeam.Side),
            Parameter(NpgsqlDbType.Integer, gameTeam.ReportedScore),
            Parameter(NpgsqlDbType.Bigint, gameTeam.ScheduleSnapshotId));
    }

    private static GameTeam MapGameTeam(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        SeasonId = reader.GetInt64(1),
        TeamSeasonId = reader.GetInt64(2),
        Side = reader.GetString(3),
        ReportedScore = ReadNullable<int>(reader, 4),
        ScheduleSnapshotId = ReadNullable<long>(reader, 5)
    };
}

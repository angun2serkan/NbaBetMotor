using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class GameRepository : PostgresRepository, IGameRepository
{
    private const string Columns = """
        game_id, season_id, bref_game_id, source_url, game_date,
        scheduled_start_at, source_start_time_text, source_start_timezone,
        status, game_type, counts_toward_regular_season, neutral_site,
        venue_id, attendance, elapsed_seconds, overtime_count, notes,
        created_at, updated_at
        """;

    public GameRepository(PostgresSession session) : base(session)
    {
    }

    public Task<Game?> GetByIdAsync(long gameId, CancellationToken cancellationToken = default) =>
        QuerySingleAsync($"SELECT {Columns} FROM nba.games WHERE game_id = $1;",
            MapGame, cancellationToken, Parameter(NpgsqlDbType.Bigint, gameId));

    public Task<Game?> GetByBrefIdAsync(string brefGameId, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brefGameId);
        return QuerySingleAsync($"SELECT {Columns} FROM nba.games WHERE bref_game_id = $1;",
            MapGame, cancellationToken, Parameter(NpgsqlDbType.Text, brefGameId));
    }

    public Task<IReadOnlyList<Game>> GetBySeasonAsync(
        long seasonId, bool regularSeasonOnly = true, CancellationToken cancellationToken = default) =>
        QueryAsync($"""
            SELECT {Columns}
            FROM nba.games
            WHERE season_id = $1
              AND (NOT $2 OR (game_type = 'regular_season' AND counts_toward_regular_season))
            ORDER BY game_date, scheduled_start_at NULLS LAST, game_id;
            """, MapGame, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, seasonId), Parameter(NpgsqlDbType.Boolean, regularSeasonOnly));

    public Task<Game> AddAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        return SaveAsync($"""
            INSERT INTO nba.games AS existing
                (season_id, bref_game_id, source_url, game_date, scheduled_start_at,
                 source_start_time_text, source_start_timezone, status, game_type,
                 counts_toward_regular_season, neutral_site, venue_id, attendance,
                 elapsed_seconds, overtime_count, notes)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16)
            ON CONFLICT (bref_game_id) DO UPDATE SET
                season_id = EXCLUDED.season_id,
                source_url = COALESCE(EXCLUDED.source_url, existing.source_url),
                game_date = EXCLUDED.game_date,
                scheduled_start_at = COALESCE(EXCLUDED.scheduled_start_at, existing.scheduled_start_at),
                source_start_time_text = COALESCE(EXCLUDED.source_start_time_text, existing.source_start_time_text),
                source_start_timezone = COALESCE(EXCLUDED.source_start_timezone, existing.source_start_timezone),
                status = EXCLUDED.status,
                game_type = EXCLUDED.game_type,
                counts_toward_regular_season = EXCLUDED.counts_toward_regular_season,
                neutral_site = EXCLUDED.neutral_site,
                venue_id = COALESCE(EXCLUDED.venue_id, existing.venue_id),
                attendance = COALESCE(EXCLUDED.attendance, existing.attendance),
                elapsed_seconds = COALESCE(EXCLUDED.elapsed_seconds, existing.elapsed_seconds),
                overtime_count = COALESCE(EXCLUDED.overtime_count, existing.overtime_count),
                notes = COALESCE(EXCLUDED.notes, existing.notes),
                updated_at = now()
            RETURNING {Columns};
            """, MapGame, cancellationToken, GameParameters(game));
    }

    public async Task<Game> UpdateAsync(Game game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        var parameters = GameParameters(game).Append(Parameter(NpgsqlDbType.Bigint, game.GameId)).ToArray();
        var storedGame = await QuerySingleAsync($"""
            UPDATE nba.games AS existing SET
                season_id = $1,
                bref_game_id = COALESCE($2, existing.bref_game_id),
                source_url = COALESCE($3, existing.source_url),
                game_date = $4,
                scheduled_start_at = COALESCE($5, existing.scheduled_start_at),
                source_start_time_text = COALESCE($6, existing.source_start_time_text),
                source_start_timezone = COALESCE($7, existing.source_start_timezone),
                status = $8,
                game_type = $9,
                counts_toward_regular_season = $10,
                neutral_site = $11,
                venue_id = COALESCE($12, existing.venue_id),
                attendance = COALESCE($13, existing.attendance),
                elapsed_seconds = COALESCE($14, existing.elapsed_seconds),
                overtime_count = COALESCE($15, existing.overtime_count),
                notes = COALESCE($16, existing.notes),
                updated_at = now()
            WHERE game_id = $17
            RETURNING {Columns};
            """, MapGame, cancellationToken, parameters);
        return storedGame ?? throw new KeyNotFoundException($"Game {game.GameId} was not found.");
    }

    private static NpgsqlParameter[] GameParameters(Game game) =>
    [
        Parameter(NpgsqlDbType.Bigint, game.SeasonId),
        Parameter(NpgsqlDbType.Text, game.BrefGameId),
        Parameter(NpgsqlDbType.Text, game.SourceUrl),
        Parameter(NpgsqlDbType.Date, game.GameDate),
        Parameter(NpgsqlDbType.TimestampTz, game.ScheduledStartAt),
        Parameter(NpgsqlDbType.Text, game.SourceStartTimeText),
        Parameter(NpgsqlDbType.Text, game.SourceStartTimezone),
        Parameter(NpgsqlDbType.Text, game.Status),
        Parameter(NpgsqlDbType.Text, game.GameType),
        Parameter(NpgsqlDbType.Boolean, game.CountsTowardRegularSeason),
        Parameter(NpgsqlDbType.Boolean, game.NeutralSite),
        Parameter(NpgsqlDbType.Bigint, game.VenueId),
        Parameter(NpgsqlDbType.Integer, game.Attendance),
        Parameter(NpgsqlDbType.Integer, game.ElapsedSeconds),
        Parameter(NpgsqlDbType.Integer, game.OvertimeCount),
        Parameter(NpgsqlDbType.Text, game.Notes)
    ];

    private static Game MapGame(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        SeasonId = reader.GetInt64(1),
        BrefGameId = ReadNullableString(reader, 2),
        SourceUrl = ReadNullableString(reader, 3),
        GameDate = reader.GetFieldValue<DateOnly>(4),
        ScheduledStartAt = ReadNullable<DateTimeOffset>(reader, 5),
        SourceStartTimeText = ReadNullableString(reader, 6),
        SourceStartTimezone = ReadNullableString(reader, 7),
        Status = reader.GetString(8),
        GameType = reader.GetString(9),
        CountsTowardRegularSeason = reader.GetBoolean(10),
        NeutralSite = reader.GetBoolean(11),
        VenueId = ReadNullable<long>(reader, 12),
        Attendance = ReadNullable<int>(reader, 13),
        ElapsedSeconds = ReadNullable<int>(reader, 14),
        OvertimeCount = ReadNullable<int>(reader, 15),
        Notes = ReadNullableString(reader, 16),
        CreatedAt = reader.GetFieldValue<DateTimeOffset>(17),
        UpdatedAt = reader.GetFieldValue<DateTimeOffset>(18)
    };
}

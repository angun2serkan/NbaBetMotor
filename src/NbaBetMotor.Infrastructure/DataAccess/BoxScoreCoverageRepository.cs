using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class BoxScoreCoverageRepository : PostgresRepository, IBoxScoreCoverageRepository
{
    private const string Columns = """
        game_id, team_season_id, scope_no, dataset, state, source_snapshot_id, checked_at,
        error_text
        """;

    public BoxScoreCoverageRepository(PostgresSession session) : base(session)
    {
    }

    public Task<BoxScoreCoverage?> GetAsync(long gameId, long teamSeasonId, short scopeNo, string dataset, CancellationToken cancellationToken = default) =>
        Db.BoxScoreCoverage.SingleOrDefaultAsync(x => x.GameId == gameId && x.TeamSeasonId == teamSeasonId && x.ScopeNo == scopeNo && x.Dataset == dataset, cancellationToken);

    public Task<IReadOnlyList<BoxScoreCoverage>> GetByGameAsync(long gameId, CancellationToken cancellationToken = default) =>
        ReadAsync(Db.BoxScoreCoverage.Where(x => x.GameId == gameId).OrderBy(x => x.TeamSeasonId).ThenBy(x => x.ScopeNo).ThenBy(x => x.Dataset), cancellationToken);

    public Task<BoxScoreCoverage> UpsertAsync(
        BoxScoreCoverage entity,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();

        var sql = $"""
            INSERT INTO nba.box_score_coverage ({Columns})
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8)
            ON CONFLICT (game_id, team_season_id, scope_no, dataset) DO UPDATE SET
                state = EXCLUDED.state,
                source_snapshot_id = EXCLUDED.source_snapshot_id,
                checked_at = EXCLUDED.checked_at,
                error_text = EXCLUDED.error_text
            RETURNING {Columns};
            """;

        return SaveAsync(sql, Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, entity.GameId),
            Parameter(NpgsqlDbType.Bigint, entity.TeamSeasonId),
            Parameter(NpgsqlDbType.Smallint, entity.ScopeNo),
            Parameter(NpgsqlDbType.Text, entity.Dataset),
            Parameter(NpgsqlDbType.Text, entity.State),
            Parameter(NpgsqlDbType.Bigint, entity.SourceSnapshotId),
            Parameter(NpgsqlDbType.TimestampTz, entity.CheckedAt),
            Parameter(NpgsqlDbType.Text, entity.ErrorText));
    }

    private static BoxScoreCoverage Map(NpgsqlDataReader reader) => new()
    {
        GameId = reader.GetInt64(0),
        TeamSeasonId = reader.GetInt64(1),
        ScopeNo = reader.GetInt16(2),
        Dataset = reader.GetString(3),
        State = reader.GetString(4),
        SourceSnapshotId = ReadNullable<long>(reader, 5),
        CheckedAt = ReadNullable<DateTimeOffset>(reader, 6),
        ErrorText = ReadNullableString(reader, 7)
    };
}

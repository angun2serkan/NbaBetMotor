using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;

namespace NbaBetMotor.Infrastructure.DataAccess;

internal sealed class SourceSnapshotRepository : PostgresRepository, ISourceSnapshotRepository
{
    public SourceSnapshotRepository(PostgresSession session) : base(session)
    {
    }

    public Task<SourceSnapshot?> GetByIdAsync(long snapshotId, CancellationToken cancellationToken = default) =>
        QuerySingleAsync(
            """
            SELECT snapshot_id, run_id, url, fetched_at, http_status,
                   body_sha256, raw_html_path, parser_version, error_text
            FROM nba.source_snapshots
            WHERE snapshot_id = $1;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, snapshotId));

    public Task<IReadOnlyList<SourceSnapshot>> GetByRunAsync(long runId, CancellationToken cancellationToken = default) =>
        QueryAsync(
            """
            SELECT snapshot_id, run_id, url, fetched_at, http_status,
                   body_sha256, raw_html_path, parser_version, error_text
            FROM nba.source_snapshots
            WHERE run_id = $1
            ORDER BY fetched_at, snapshot_id;
            """,
            Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, runId));

    public Task<SourceSnapshot> AddAsync(SourceSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshot.Url);
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshot.ParserVersion);

        return SaveAsync(
            """
            INSERT INTO nba.source_snapshots
                (run_id, url, http_status, body_sha256, raw_html_path, parser_version, error_text)
            VALUES ($1, $2, $3, $4, $5, $6, $7)
            RETURNING snapshot_id, run_id, url, fetched_at, http_status,
                      body_sha256, raw_html_path, parser_version, error_text;
            """,
            Map, cancellationToken,
            Parameter(NpgsqlDbType.Bigint, snapshot.RunId),
            Parameter(NpgsqlDbType.Text, snapshot.Url),
            Parameter(NpgsqlDbType.Smallint, snapshot.HttpStatus),
            Parameter(NpgsqlDbType.Text, snapshot.BodySha256),
            Parameter(NpgsqlDbType.Text, snapshot.RawHtmlPath),
            Parameter(NpgsqlDbType.Text, snapshot.ParserVersion),
            Parameter(NpgsqlDbType.Text, snapshot.ErrorText));
    }

    private static SourceSnapshot Map(NpgsqlDataReader reader) => new()
    {
        SnapshotId = reader.GetInt64(0),
        RunId = reader.GetInt64(1),
        Url = reader.GetString(2),
        FetchedAt = reader.GetFieldValue<DateTimeOffset>(3),
        HttpStatus = ReadNullable<short>(reader, 4),
        BodySha256 = ReadNullableString(reader, 5),
        RawHtmlPath = ReadNullableString(reader, 6),
        ParserVersion = reader.GetString(7),
        ErrorText = ReadNullableString(reader, 8)
    };
}

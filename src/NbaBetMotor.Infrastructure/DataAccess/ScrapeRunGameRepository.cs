using System.Text.Json;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;
namespace NbaBetMotor.Infrastructure.DataAccess;
internal sealed class ScrapeRunGameRepository : PostgresRepository, IScrapeRunGameRepository
{
    private readonly PostgresSession _session;
    public ScrapeRunGameRepository(PostgresSession session) : base(session) => _session = session;
    private const string Columns = "run_id,game_key,bref_game_id,game_id,game_date,away_team,home_team,away_bref_code,home_bref_code,source_url,away_score,home_score,status,attempts,source_snapshot_id,error_text,started_at,finished_at";
    public async Task RegisterAsync(IReadOnlyList<ScrapeRunGame> games, CancellationToken cancellationToken = default)
    {
        if (games.Count == 0) return;
        var data = JsonSerializer.Serialize(games.Select(g => new
        {
            run_id = g.RunId,
            game_key = g.GameKey,
            bref_game_id = g.BrefGameId,
            game_id = g.GameId,
            game_date = g.GameDate,
            away_team = g.AwayTeam,
            home_team = g.HomeTeam,
            away_bref_code = g.AwayBrefCode,
            home_bref_code = g.HomeBrefCode,
            source_url = g.SourceUrl,
            away_score = g.AwayScore,
            home_score = g.HomeScore,
            status = g.Status,
            source_snapshot_id = g.SourceSnapshotId,
            error_text = g.ErrorText,
            attempts = g.Attempts
        }));
        await using var command = _session.CreateCommand("""
            INSERT INTO nba.scrape_run_games (run_id,game_key,bref_game_id,game_id,game_date,away_team,home_team,
                away_bref_code,home_bref_code,source_url,away_score,home_score,status,source_snapshot_id,error_text,attempts)
            SELECT run_id,game_key,bref_game_id,game_id,game_date,away_team,home_team,away_bref_code,home_bref_code,
                source_url,away_score,home_score,status,source_snapshot_id,error_text,attempts
            FROM jsonb_to_recordset($1) AS t(run_id bigint,game_key text,bref_game_id text,game_id bigint,
                game_date date,away_team text,home_team text,away_bref_code text,home_bref_code text,
                source_url text,away_score integer,home_score integer,status text,source_snapshot_id bigint,error_text text,attempts integer)
            ON CONFLICT (run_id,game_key) DO NOTHING;
            """);
        command.Parameters.Add(Parameter(NpgsqlDbType.Jsonb, data));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
    public async Task SetStateAsync(long runId, string gameKey, string status, long? gameId = null,
        long? snapshotId = null, string? error = null, CancellationToken cancellationToken = default)
    {
        await using var command = _session.CreateCommand("""
            UPDATE nba.scrape_run_games SET status=$3, game_id=coalesce($4,game_id),
                source_snapshot_id=coalesce($5,source_snapshot_id), error_text=$6,
                attempts=attempts+CASE WHEN $3='processing' THEN 1 ELSE 0 END,
                started_at=CASE WHEN $3='processing' THEN now() ELSE started_at END,
                finished_at=CASE WHEN $3 IN ('pending','processing') THEN NULL ELSE now() END
            WHERE run_id=$1 AND game_key=$2;
            """);
        command.Parameters.AddRange(new NpgsqlParameter[] {Parameter(NpgsqlDbType.Bigint,runId),Parameter(NpgsqlDbType.Text,gameKey),
            Parameter(NpgsqlDbType.Text,status),Parameter(NpgsqlDbType.Bigint,gameId),Parameter(NpgsqlDbType.Bigint,snapshotId),Parameter(NpgsqlDbType.Text,error) });
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The tracked scrape game was not found.");
    }
    public async Task FinishPendingAsync(long runId, string reason, CancellationToken cancellationToken = default)
    {
        await using var command = _session.CreateCommand("""
            UPDATE nba.scrape_run_games SET status='interrupted',error_text=$2,finished_at=now()
            WHERE run_id=$1 AND status IN ('pending','processing');
            """);
        command.Parameters.AddRange(new NpgsqlParameter[] { Parameter(NpgsqlDbType.Bigint, runId), Parameter(NpgsqlDbType.Text, reason) });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
    public async Task<ScrapeGameSummary> GetSummaryAsync(long runId, CancellationToken cancellationToken = default) =>
        (await QuerySingleAsync("""
            SELECT count(*) FILTER (WHERE status<>'excluded')::int,
                count(*) FILTER (WHERE status='succeeded')::int,
                count(*) FILTER (WHERE status='already_saved')::int,
                count(*) FILTER (WHERE status='failed')::int,
                count(*) FILTER (WHERE status='pending')::int,
                count(*) FILTER (WHERE status='processing')::int,
                count(*) FILTER (WHERE status='interrupted')::int,
                count(*) FILTER (WHERE status='not_ready')::int
            FROM nba.scrape_run_games WHERE run_id=$1;
            """, r => new ScrapeGameSummary(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7)),
            cancellationToken, Parameter(NpgsqlDbType.Bigint, runId)))!;
    public Task<IReadOnlyList<ScrapeRunGame>> GetByRunAsync(long runId, CancellationToken cancellationToken = default) =>
        QueryAsync($"SELECT {Columns} FROM nba.scrape_run_games WHERE run_id=$1 ORDER BY game_date,game_key;", Map,
            cancellationToken, Parameter(NpgsqlDbType.Bigint, runId));
    public Task<IReadOnlyList<ScrapeRunGame>> GetPageAsync(long runId, bool saved, int page, int pageSize,
        CancellationToken cancellationToken = default) => QueryAsync($"""
            SELECT {Columns} FROM nba.scrape_run_games WHERE run_id=$1 AND status<>'excluded'
                AND (status IN ('succeeded','already_saved'))=$2
            ORDER BY CASE WHEN status IN ('failed','interrupted') THEN 0 ELSE 1 END,game_date,game_key
            LIMIT $3 OFFSET $4;
            """, Map, cancellationToken, Parameter(NpgsqlDbType.Bigint, runId), Parameter(NpgsqlDbType.Boolean, saved),
            Parameter(NpgsqlDbType.Integer, pageSize), Parameter(NpgsqlDbType.Integer, checked((page - 1) * pageSize)));
    private static ScrapeRunGame Map(NpgsqlDataReader r) => new()
    {
        RunId = r.GetInt64(0),
        GameKey = r.GetString(1),
        BrefGameId = ReadNullableString(r, 2),
        GameId = ReadNullable<long>(r, 3),
        GameDate = r.GetFieldValue<DateOnly>(4),
        AwayTeam = r.GetString(5),
        HomeTeam = r.GetString(6),
        AwayBrefCode = r.GetString(7),
        HomeBrefCode = r.GetString(8),
        SourceUrl = ReadNullableString(r, 9),
        AwayScore = ReadNullable<int>(r, 10),
        HomeScore = ReadNullable<int>(r, 11),
        Status = r.GetString(12),
        Attempts = r.GetInt32(13),
        SourceSnapshotId = ReadNullable<long>(r, 14),
        ErrorText = ReadNullableString(r, 15),
        StartedAt = ReadNullable<DateTimeOffset>(r, 16),
        FinishedAt = ReadNullable<DateTimeOffset>(r, 17)
    };
}

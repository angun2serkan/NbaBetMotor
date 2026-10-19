using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Domain.Entities;
using Npgsql;
using NpgsqlTypes;
namespace NbaBetMotor.Infrastructure.DataAccess;
internal sealed class ScrapeRunGameRepository : PostgresRepository, IScrapeRunGameRepository
{
    public async Task MarkReviewedAsync(long gameId, CancellationToken cancellationToken = default) =>
        await Db.ScrapeRunGames.Where(x => x.GameId == gameId && x.Status == "needs_review")
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.Status, "succeeded").SetProperty(x => x.ErrorText, (string?)null), cancellationToken);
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
        await using var command = await _session.CreateCommandAsync("""
            INSERT INTO nba.scrape_run_games (run_id,game_key,bref_game_id,game_id,game_date,away_team,home_team,
                away_bref_code,home_bref_code,source_url,away_score,home_score,status,source_snapshot_id,error_text,attempts)
            SELECT run_id,game_key,bref_game_id,game_id,game_date,away_team,home_team,away_bref_code,home_bref_code,
                source_url,away_score,home_score,status,source_snapshot_id,error_text,attempts
            FROM jsonb_to_recordset($1) AS t(run_id bigint,game_key text,bref_game_id text,game_id bigint,
                game_date date,away_team text,home_team text,away_bref_code text,home_bref_code text,
                source_url text,away_score integer,home_score integer,status text,source_snapshot_id bigint,error_text text,attempts integer)
            ON CONFLICT (run_id,game_key) DO NOTHING;
            """, cancellationToken);
        command.Parameters.Add(Parameter(NpgsqlDbType.Jsonb, data));
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
    public async Task SetStateAsync(long runId, string gameKey, string status, long? gameId = null,
        long? snapshotId = null, string? error = null, CancellationToken cancellationToken = default)
    {
        await using var command = await _session.CreateCommandAsync("""
            UPDATE nba.scrape_run_games SET status=$3, game_id=coalesce($4,game_id),
                source_snapshot_id=coalesce($5,source_snapshot_id), error_text=$6,
                attempts=attempts+CASE WHEN $3='processing' THEN 1 ELSE 0 END,
                started_at=CASE WHEN $3='processing' THEN now() ELSE started_at END,
                finished_at=CASE WHEN $3 IN ('pending','processing') THEN NULL ELSE now() END
            WHERE run_id=$1 AND game_key=$2;
            """, cancellationToken);
        command.Parameters.AddRange(new NpgsqlParameter[] {Parameter(NpgsqlDbType.Bigint,runId),Parameter(NpgsqlDbType.Text,gameKey),
            Parameter(NpgsqlDbType.Text,status),Parameter(NpgsqlDbType.Bigint,gameId),Parameter(NpgsqlDbType.Bigint,snapshotId),Parameter(NpgsqlDbType.Text,error) });
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("The tracked scrape game was not found.");
    }
    public async Task FinishPendingAsync(long runId, string reason, CancellationToken cancellationToken = default)
    {
        await using var command = await _session.CreateCommandAsync("""
            UPDATE nba.scrape_run_games SET status='interrupted',error_text=$2,finished_at=now()
            WHERE run_id=$1 AND status IN ('pending','processing');
            """, cancellationToken);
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
                count(*) FILTER (WHERE status='not_ready')::int,
                count(*) FILTER (WHERE status='needs_review')::int
            FROM nba.scrape_run_games WHERE run_id=$1;
            """, r => new ScrapeGameSummary(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8)),
            cancellationToken, Parameter(NpgsqlDbType.Bigint, runId)))!;
    public Task<IReadOnlyList<ScrapeRunGame>> GetByRunAsync(long runId, CancellationToken cancellationToken = default) =>
        ReadAsync(Db.ScrapeRunGames.Where(x => x.RunId == runId).OrderBy(x => x.GameDate).ThenBy(x => x.GameKey), cancellationToken);
    public Task<IReadOnlyList<ScrapeRunGame>> GetPageAsync(long runId, bool saved, int page, int pageSize,
        CancellationToken cancellationToken = default) =>
        ReadAsync(Db.ScrapeRunGames.Where(x => x.RunId == runId && x.Status != "excluded"
            && ((x.Status == "succeeded" || x.Status == "already_saved") == saved))
            .OrderBy(x => x.Status == "failed" || x.Status == "interrupted" ? 0 : 1)
            .ThenBy(x => x.GameDate).ThenBy(x => x.GameKey)
            .Skip(checked((page - 1) * pageSize)).Take(pageSize), cancellationToken);
}

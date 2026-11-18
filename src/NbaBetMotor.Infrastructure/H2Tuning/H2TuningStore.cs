using System.Text.Json.Nodes;
using NbaBetMotor.Application.Models;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2Tuning;

public sealed class H2TuningStore(NpgsqlDataSource source)
{
    public async Task<JsonObject> ListAsync(int page, int pageSize, CancellationToken token)
    {
        ValidatePage(page, pageSize);
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('page',@page,'pageSize',@size,
                'total',(SELECT count(*) FROM ml.h2_published_tuning_reports),
                'items',coalesce((SELECT jsonb_agg(to_jsonb(p) ORDER BY p."createdAt" DESC,
                    CASE p.kind WHEN 'comparison' THEN 0 WHEN 'tuned' THEN 1 ELSE 2 END,p.id DESC)
                    FROM (SELECT id,title,kind,created_at AS "createdAt" FROM ml.h2_published_tuning_reports
                          ORDER BY created_at DESC,CASE kind WHEN 'comparison' THEN 0 WHEN 'tuned' THEN 1 ELSE 2 END,
                          id DESC LIMIT @size OFFSET @offset) p),'[]'))::text
            """);
        AddPage(cmd, page, pageSize);
        return (await ReadAsync(cmd, token))!;
    }

    public async Task<JsonObject> ProgressAsync(CancellationToken token)
    {
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('run',(SELECT jsonb_build_object('id',id,'status',status,
                    'completedUnits',completed_units,'totalUnits',total_units,'unitLabel',unit_label,'updatedAt',updated_at)
                FROM ml.h2_tuning_runs ORDER BY created_at DESC,id DESC LIMIT 1))::text
            """);
        return (await ReadAsync(cmd, token))!;
    }

    public async Task<JsonObject?> FindAsync(Guid id, CancellationToken token)
    {
        await using var cmd = source.CreateCommand("""
            SELECT (document || jsonb_build_object('id',id,'runId',run_id,'kind',kind,
                'title',title,'createdAt',created_at,'status','completed','reportType','h2_minutes_tuning'))::text
            FROM ml.h2_published_tuning_reports WHERE id=@id
            """);
        cmd.Parameters.AddWithValue("id", id);
        return await ReadAsync(cmd, token);
    }

    public async Task<JsonObject> SliceAsync(Guid id, int season, string group, CancellationToken token)
    {
        if (season is not (0 or 2023 or 2024 or 2025 or 2026) ||
            group is not ("all" or "starter" or "bench_played" or "bench_zero" or "unknown"))
            throw new H2MinutesStudyValidationException("R13 için geçerli bir sezon ve oyuncu rolü seçin.");
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('reportId',p.id,'season',@season,'group',@grp,'metrics',s.metrics)::text
            FROM ml.h2_published_tuning_reports p LEFT JOIN ml.h2_tuning_slices s
              ON s.report_id=p.id AND s.season=@season AND s.player_group=@grp
            WHERE p.id=@id
            """);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("season", season);
        cmd.Parameters.AddWithValue("grp", group);
        return await ReadAsync(cmd, token) ?? throw new KeyNotFoundException();
    }

    public async Task<JsonObject> SelectionsAsync(Guid id, string? key, int season, int page, int pageSize, CancellationToken token)
    {
        ValidatePage(page, pageSize);
        if (season is not (0 or 2023 or 2024 or 2025 or 2026))
            throw new H2MinutesStudyValidationException("R13 için geçerli bir sezon seçin.");
        var choice = string.IsNullOrEmpty(key) ? "" : key;
        if (choice != "" && choice != "global" &&
            !new[] { "ridge", "random_forest", "catboost", "ebm" }
                .SelectMany(model => new[] { "core", "selected", "wide", "adaptive" }.Select(set => model + "/" + set))
                .Contains(choice, StringComparer.Ordinal))
            throw new H2MinutesStudyValidationException("Geçerli model ve girdi kümesinin seçim geçmişini isteyin.");
        await using var cmd = source.CreateCommand("""
            WITH report AS (SELECT run_id FROM ml.h2_published_tuning_reports WHERE id=@id)
            SELECT jsonb_build_object('reportId',@id,'page',@page,'pageSize',@size,'key',@key,'season',@season,
                'total',(SELECT count(*) FROM ml.h2_tuning_selections
                         WHERE run_id=report.run_id AND (@key='' OR choice_key=@key)
                         AND (@season=0 OR (selection->>'season')::int=@season)),
                'items',coalesce((SELECT jsonb_agg(p.value ORDER BY p.day DESC,p.choice_key)
                    FROM (SELECT day,choice_key,
                          selection || jsonb_build_object('day',day,'choiceKey',choice_key) AS value
                          FROM ml.h2_tuning_selections
                          WHERE run_id=report.run_id AND (@key='' OR choice_key=@key)
                          AND (@season=0 OR (selection->>'season')::int=@season)
                          ORDER BY day DESC,choice_key LIMIT @size OFFSET @offset) p),'[]'))::text
            FROM report
            """);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("key", choice);
        cmd.Parameters.AddWithValue("season", season);
        AddPage(cmd, page, pageSize);
        return await ReadAsync(cmd, token) ?? throw new KeyNotFoundException();
    }

    private static void ValidatePage(int page, int pageSize)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100)
            throw new H2MinutesStudyValidationException("Geçerli sayfa ve 1–100 arası sayfa büyüklüğü gönderin.");
    }

    private static void AddPage(NpgsqlCommand cmd, int page, int pageSize)
    {
        cmd.Parameters.AddWithValue("page", page);
        cmd.Parameters.AddWithValue("size", pageSize);
        cmd.Parameters.AddWithValue("offset", (page - 1) * pageSize);
    }

    private static async Task<JsonObject?> ReadAsync(NpgsqlCommand cmd, CancellationToken token) =>
        await cmd.ExecuteScalarAsync(token) is string value ? JsonNode.Parse(value)!.AsObject() : null;
}

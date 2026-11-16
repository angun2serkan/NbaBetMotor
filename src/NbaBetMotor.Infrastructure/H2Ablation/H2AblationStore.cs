using System.Text.Json.Nodes;
using NbaBetMotor.Application.Models;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2Ablation;

public sealed class H2AblationStore(NpgsqlDataSource source)
{
    public async Task<JsonObject> ListAsync(int page, int pageSize, CancellationToken token)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100)
            throw new H2MinutesStudyValidationException("Geçerli sayfa ve 1–100 arası sayfa büyüklüğü gönderin.");
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('page',@page,'pageSize',@size,
                'total',(SELECT count(*) FROM ml.h2_published_ablation_reports),
                'items',coalesce((SELECT jsonb_agg(to_jsonb(p) ORDER BY p."createdAt" DESC,p.id DESC)
                    FROM (SELECT id,title,created_at AS "createdAt" FROM ml.h2_published_ablation_reports
                          ORDER BY created_at DESC,id DESC LIMIT @size OFFSET @offset) p),'[]'))::text
            """);
        cmd.Parameters.AddWithValue("page", page);
        cmd.Parameters.AddWithValue("size", pageSize);
        cmd.Parameters.AddWithValue("offset", (page - 1) * pageSize);
        return (await ReadAsync(cmd, token))!;
    }

    public async Task<JsonObject> ProgressAsync(CancellationToken token)
    {
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('run',(SELECT jsonb_build_object('id',id,'status',status,
                    'completedUnits',completed_units,'totalUnits',total_units,'unitLabel',unit_label,'updatedAt',updated_at)
                FROM ml.h2_ablation_runs ORDER BY created_at DESC,id DESC LIMIT 1))::text
            """);
        return (await ReadAsync(cmd, token))!;
    }

    public async Task<JsonObject?> FindAsync(Guid id, CancellationToken token)
    {
        await using var cmd = source.CreateCommand("""
            SELECT (document || jsonb_build_object('id',id,'sourceAllocationId',source_allocation_id,
                'title',title,'createdAt',created_at,'status','completed','reportType','h2_minutes_ablation'))::text
            FROM ml.h2_published_ablation_reports WHERE id=@id
            """);
        cmd.Parameters.AddWithValue("id", id);
        return await ReadAsync(cmd, token);
    }

    public async Task<JsonObject> SliceAsync(Guid id, int season, string group, CancellationToken token)
    {
        if (season is not (0 or 2023 or 2024 or 2025 or 2026) ||
            group is not ("all" or "starter" or "bench_played" or "bench_zero" or "unknown"))
            throw new H2MinutesStudyValidationException("R12 için geçerli bir sezon ve oyuncu rolü seçin.");
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('reportId',p.id,'season',@season,'group',@grp,'metrics',s.metrics)::text
            FROM ml.h2_published_ablation_reports p LEFT JOIN ml.h2_ablation_slices s
              ON s.report_id=p.id AND s.season=@season AND s.player_group=@grp
            WHERE p.id=@id
            """);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("season", season);
        cmd.Parameters.AddWithValue("grp", group);
        return await ReadAsync(cmd, token) ?? throw new KeyNotFoundException();
    }

    private static async Task<JsonObject?> ReadAsync(NpgsqlCommand cmd, CancellationToken token) =>
        await cmd.ExecuteScalarAsync(token) is string value ? JsonNode.Parse(value)!.AsObject() : null;
}

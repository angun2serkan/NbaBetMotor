using System.Text.Json.Nodes;
using NbaBetMotor.Application.Models;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2Allocation;

public sealed partial class H2AllocationStore(NpgsqlDataSource source)
{
    public async Task<JsonObject> ListAsync(int page, int pageSize, CancellationToken token)
    {
        ValidatePage(page, pageSize);
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('page',@page,'pageSize',@size,
                'total',(SELECT count(*) FROM ml.h2_allocation_reports WHERE document IS NOT NULL),
                'items',coalesce((SELECT jsonb_agg(to_jsonb(p) ORDER BY p."createdAt" DESC,p.id DESC)
                FROM (SELECT id,title,created_at AS "createdAt",source_run_id AS "sourceRunId"
                      FROM ml.h2_allocation_reports WHERE document IS NOT NULL
                      ORDER BY created_at DESC,id DESC LIMIT @size OFFSET @offset) p),'[]'))::text
            """);
        AddPage(cmd, page, pageSize);
        return (await ReadObject(cmd, token))!;
    }

    public async Task<JsonObject?> FindAsync(Guid id, CancellationToken token)
    {
        await using var cmd = source.CreateCommand("""
            SELECT (document || jsonb_build_object('id',id,'sourceRunId',source_run_id,
                'title',title,'createdAt',created_at,'status','completed','reportType','h2_minutes_allocation'))::text
            FROM ml.h2_allocation_reports WHERE id=@id AND document IS NOT NULL
            """);
        cmd.Parameters.AddWithValue("id", id);
        return await ReadObject(cmd, token);
    }

    public async Task<JsonObject> SliceAsync(Guid id, int season, string group, CancellationToken token)
    {
        ValidateSelection(season, group);
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('reportId',r.id,'season',@season,'group',@grp,'metrics',s.metrics)::text
            FROM ml.h2_allocation_reports r LEFT JOIN ml.h2_allocation_slices s
              ON s.report_id=r.id AND s.season=@season AND s.player_group=@grp
            WHERE r.id=@id AND r.document IS NOT NULL
            """);
        cmd.Parameters.AddWithValue("id", id);
        cmd.Parameters.AddWithValue("season", season);
        cmd.Parameters.AddWithValue("grp", group);
        return await ReadObject(cmd, token) ?? throw new KeyNotFoundException();
    }

    private static void ValidateSelection(int season, string group)
    {
        if (season is not (0 or 2023 or 2024 or 2025 or 2026) ||
            group is not ("all" or "starter" or "bench_played" or "bench_zero" or "unknown"))
            throw new H2MinutesStudyValidationException("R11 için geçerli bir sezon ve oyuncu rolü seçin.");
    }

    private static void ValidatePage(int page, int pageSize)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100)
            throw new H2MinutesStudyValidationException("Geçerli sayfa ve 1–100 arası sayfa büyüklüğü gönderin.");
    }

    private static void AddPage(NpgsqlCommand cmd, int page, int size)
    {
        cmd.Parameters.AddWithValue("page", page);
        cmd.Parameters.AddWithValue("size", size);
        cmd.Parameters.AddWithValue("offset", (page - 1) * size);
    }

    private static async Task<JsonObject?> ReadObject(NpgsqlCommand cmd, CancellationToken token) =>
        await cmd.ExecuteScalarAsync(token) is string value ? JsonNode.Parse(value)!.AsObject() : null;
}

using System.Text.Json.Nodes;
using NbaBetMotor.Application.Models;
using Npgsql;

namespace NbaBetMotor.Infrastructure.H2Research;

public sealed class H2ResearchStore(NpgsqlDataSource source)
{
    public async Task<JsonObject> ListAsync(int page, int pageSize, CancellationToken token)
    {
        if (page is < 1 or > 100000 || pageSize is < 1 or > 100)
            throw new H2MinutesStudyValidationException("Geçerli sayfa ve 1–100 arası sayfa büyüklüğü gönderin.");
        await using var command = source.CreateCommand("""
            WITH latest AS (
                SELECT publication_id FROM ml.h2_published_research_reports
                ORDER BY created_at DESC,publication_id DESC LIMIT 1
            ), research AS (
                SELECT r.* FROM ml.h2_research_reports r JOIN latest USING (publication_id)
            ), page_items AS (
                SELECT id,question_id AS "questionId",step,title,document->>'summary' AS summary,
                       document->'candidates' AS candidates,source_run_id AS "sourceRunId",created_at AS "createdAt"
                FROM research ORDER BY question_id LIMIT @size OFFSET @offset
            )
            SELECT jsonb_build_object(
                'publicationId',(SELECT publication_id FROM latest),
                'page',@page,'pageSize',@size,'total',(SELECT count(*) FROM research),
                'items',coalesce((SELECT jsonb_agg(to_jsonb(p) ORDER BY p."questionId") FROM page_items p),'[]'),
                'candidates',coalesce((SELECT jsonb_agg(c.item || jsonb_build_object(
                        'questionId',r.question_id,'step',r.step,'reportId',r.id) ORDER BY r.question_id,c.ord)
                    FROM research r CROSS JOIN LATERAL jsonb_array_elements(r.document->'candidates')
                    WITH ORDINALITY c(item,ord)),'[]'))::text
            """);
        command.Parameters.AddWithValue("page", page);
        command.Parameters.AddWithValue("size", pageSize);
        command.Parameters.AddWithValue("offset", (page - 1) * pageSize);
        return (await ReadObject(command, token))!;
    }

    public async Task<JsonObject?> FindReportAsync(Guid id, CancellationToken token)
    {
        await using var command = source.CreateCommand("""
            SELECT (document || jsonb_build_object('id',id,'publicationId',publication_id,
                'reportType','h2_research_synthesis','status','completed','questionId',question_id,'step',step,
                'sourceRunId',source_run_id,'title',title,'createdAt',created_at))::text
            FROM ml.h2_published_research_reports WHERE id=@id
            """);
        command.Parameters.AddWithValue("id", id);
        return await ReadObject(command, token);
    }

    public async Task<JsonObject> SliceAsync(Guid id, string model, int season, string group, CancellationToken token)
    {
        if (model is not ("ridge" or "random_forest" or "catboost" or "ebm")
            || season is not (0 or 2023 or 2024 or 2025 or 2026)
            || group is not ("all" or "starter" or "bench_played" or "bench_zero" or "unknown"))
            throw new H2MinutesStudyValidationException("Araştırma için geçerli bir model, sezon ve oyuncu grubu seçin.");
        await using var command = source.CreateCommand("""
            SELECT jsonb_build_object('reportId',r.id,'model',@model,'season',@season,
                                      'group',@grp,'metrics',s.metrics)::text
            FROM ml.h2_published_research_reports r
            LEFT JOIN ml.h2_research_slices s ON s.report_id=r.id AND s.model=@model
                AND s.season=@season AND s.player_group=@grp
            WHERE r.id=@id
            """);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("model", model);
        command.Parameters.AddWithValue("season", season);
        command.Parameters.AddWithValue("grp", group);
        return await ReadObject(command, token) ?? throw new KeyNotFoundException();
    }

    private static async Task<JsonObject?> ReadObject(NpgsqlCommand command, CancellationToken token) =>
        await command.ExecuteScalarAsync(token) is string json ? JsonNode.Parse(json)!.AsObject() : null;
}

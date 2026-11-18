using System.Text.Json.Nodes;
using NbaBetMotor.Application.Models;
using Npgsql;
using NbaBetMotor.Infrastructure.H2Usage;

namespace NbaBetMotor.Infrastructure.H2Hurdle;

public sealed partial class H2HurdleStore(NpgsqlDataSource source)
{
    public async Task<JsonObject> ListAsync(int page, int pageSize, CancellationToken token)
    {
        ValidatePage(page,pageSize);
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('page',@page,'pageSize',@size,
              'total',(SELECT count(*) FROM ml.h2_published_hurdle_reports WHERE id=run_id),
              'items',coalesce((SELECT jsonb_agg(to_jsonb(p) ORDER BY p."createdAt" DESC,p.id DESC)
                FROM (SELECT id,title,created_at AS "createdAt" FROM ml.h2_published_hurdle_reports WHERE id=run_id
                ORDER BY created_at DESC,id DESC LIMIT @size OFFSET @offset) p),'[]'))::text
            """);
        AddPage(cmd,page,pageSize);
        return (await ReadAsync(cmd,token))!;
    }

    public async Task<JsonObject> ProgressAsync(CancellationToken token)
    {
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('run',(SELECT jsonb_build_object('id',id,'status',status,
              'completedUnits',completed_units,'totalUnits',total_units,'unitLabel',unit_label,'updatedAt',updated_at)
              FROM ml.h2_hurdle_runs ORDER BY created_at DESC,id DESC LIMIT 1))::text
            """);
        return (await ReadAsync(cmd,token))!;
    }

    public async Task<JsonObject?> FindAsync(Guid id, CancellationToken token)
    {
        await using var cmd = source.CreateCommand("""
            SELECT (document || jsonb_build_object('id',id,'title',title,'createdAt',created_at,
              'status','completed','reportType','h2_minutes_hurdle'))::text
            FROM ml.h2_published_hurdle_reports WHERE id=@id
            """);
        cmd.Parameters.AddWithValue("id",id);
        return await ReadAsync(cmd,token);
    }

    public async Task<JsonObject> OptionsAsync(Guid id, CancellationToken token)
    {
        await using var cmd = source.CreateCommand("""
            SELECT jsonb_build_object('reportId',p.id,
              'experiments',coalesce((SELECT jsonb_agg(jsonb_build_object('id',source_id,
                'key',model||'/'||method_id,'study','r14b','model',model,'variant',method_id,
                'label',label,'stages',metadata->'stages','metadata',metadata)
                ORDER BY model,source_id) FROM ml.h2_hurdle_methods WHERE run_id=p.run_id),'[]'),
              'teams',coalesce((SELECT jsonb_agg(to_jsonb(t) ORDER BY t.season,t.name,t.id)
                FROM (SELECT DISTINCT r.team_id AS id,r.team_name AS name,r.season
                  FROM ml.h2_usage_rows r JOIN ml.h2_hurdle_runs u ON u.source_usage_id=r.run_id
                  WHERE u.id=p.run_id) t),'[]'),
              'windows',jsonb_build_array(0,5,10,20),
              'defaults',jsonb_build_object('sourceId',(p.document->>'defaultSourceId')::int,
                'compareSourceId',(p.document->>'compareSourceId')::int,
                'stage','allocated','window',0,'grouping','minutes','widthMinutes',8))::text
            FROM ml.h2_published_hurdle_reports p WHERE p.id=@id
            """);
        cmd.Parameters.AddWithValue("id",id);
        return await ReadAsync(cmd,token) ?? throw new KeyNotFoundException();
    }

    private async Task ValidateSourceAsync(Guid id, UsageFilter filter, CancellationToken token)
    {
        ValidateFilter(filter);
        await using var cmd = source.CreateCommand("""
            SELECT s.source_id,s.metadata->'stages' FROM ml.h2_hurdle_methods s
            JOIN ml.h2_published_hurdle_reports p ON p.run_id=s.run_id
            WHERE p.id=@id AND (s.source_id=@source OR s.source_id=@compare)
            """);
        cmd.Parameters.AddWithValue("id",id);
        cmd.Parameters.AddWithValue("source",filter.SourceId);
        cmd.Parameters.AddWithValue("compare",filter.CompareSourceId ?? filter.SourceId);
        var found = new HashSet<int>();
        await using var reader = await cmd.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            var stages = JsonNode.Parse(reader.GetString(1))!.AsArray();
            if (!stages.Any(x => (string?)x == filter.Stage))
                throw Invalid("Seçilen tahmin aşaması bu kaynakta bulunmuyor.");
            found.Add(reader.GetInt32(0));
        }
        if (!found.Contains(filter.SourceId) || (filter.CompareSourceId is int compared && !found.Contains(compared)))
            throw new KeyNotFoundException();
    }

    private static void ValidateFilter(UsageFilter f)
    {
        if (f.SourceId<1 || f.CompareSourceId is <1 || f.Stage is not ("raw" or "allocated") ||
            f.Window is not (0 or 5 or 10 or 20) || f.Grouping is not ("minutes" or "rank" or "topk") ||
            f.WidthMinutes is <1 or >48 || f.Season is not (0 or 2023 or 2024 or 2025 or 2026) ||
            f.TeamId<0 || f.MinHistory<0 || f.MinHistory>10000 ||
            f.Depth is not ("all" or "first" or "other" or "unknown") ||
            f.Starter is not ("all" or "yes" or "no" or "unknown") ||
            f.PredictionSource is not ("all" or "model" or "fallback") || f.Search?.Length>100)
            throw Invalid("R14 için geçerli kaynak, süre, sıra ve kapsam filtreleri gönderin.");
        Range(f.MinMeanMinutes,f.MaxMeanMinutes,48,"Geçmiş süre");
        Range(f.MinH1Minutes,f.MaxH1Minutes,24,"H1 süresi");
        Range(f.MinAbsMargin,f.MaxAbsMargin,200,"Devre farkı");
        if (f.Bucket is { Length:>0 } bucket && bucket != "unknown" &&
            (bucket.Length<2 || !int.TryParse(bucket[1..],out var rank) || rank<0 || rank>100 ||
             bucket[0] != (f.Grouping=="minutes" ? 'm' : f.Grouping=="rank" ? 'r' : 't')))
            throw Invalid("Seçili grup anahtarı gruplama biçimiyle eşleşmiyor.");
    }

    private static void Range(decimal? low, decimal? high, decimal cap, string label)
    {
        if (low<0 || high<0 || low>cap || high>cap || (low is not null && high is not null && low>high))
            throw Invalid(label+" aralığı geçersiz.");
    }

    private static void ValidatePage(int page,int size)
    {
        if (page is <1 or >100000 || size is <1 or >100) throw Invalid("Geçerli sayfa ve 1–100 arası büyüklük gönderin.");
    }

    private static H2MinutesStudyValidationException Invalid(string message) => new(message);

    private static void AddPage(NpgsqlCommand cmd,int page,int size)
    {
        cmd.Parameters.AddWithValue("page",page);
        cmd.Parameters.AddWithValue("size",size);
        cmd.Parameters.AddWithValue("offset",(page-1)*size);
    }

    private static async Task<JsonObject?> ReadAsync(NpgsqlCommand cmd,CancellationToken token) =>
        await cmd.ExecuteScalarAsync(token) is string value ? JsonNode.Parse(value)!.AsObject() : null;
}

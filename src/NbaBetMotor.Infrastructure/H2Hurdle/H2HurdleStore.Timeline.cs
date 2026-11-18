using System.Text.Json;
using System.Text.Json.Nodes;
using NbaBetMotor.Infrastructure.H2Usage;

namespace NbaBetMotor.Infrastructure.H2Hurdle;

public sealed partial class H2HurdleStore
{
    public async Task<JsonObject> TimelineAsync(Guid id,UsageFilter filter,int page,int pageSize,CancellationToken token)
    {
        ValidatePage(page,pageSize);
        await ValidateSourceAsync(id,filter,token);
        await using var cmd=source.CreateCommand("""
            WITH selected AS (
              SELECT c.day,c.model,c.method_id,c.document
              FROM ml.h2_published_hurdle_reports p
              JOIN ml.h2_hurdle_methods m ON m.run_id=p.run_id AND m.source_id=@source
              JOIN ml.h2_hurdle_calibration c ON c.run_id=m.run_id AND c.model=m.model AND c.method_id=m.method_id
              WHERE p.id=@id AND (@season=0 OR (c.document->>'season')::int=@season))
            SELECT jsonb_build_object('reportId',@id,'filters',@filters::jsonb,'page',@page,'pageSize',@size,
              'total',(SELECT count(*) FROM selected),
              'items',coalesce((SELECT jsonb_agg(document || jsonb_build_object('day',day,'model',model,'method',method_id)
                ORDER BY day DESC,model,method_id)
                FROM (SELECT * FROM selected ORDER BY day DESC,model,method_id LIMIT @size OFFSET @offset) t),'[]'))::text
            """);
        cmd.Parameters.AddWithValue("id",id);
        cmd.Parameters.AddWithValue("source",filter.SourceId);
        cmd.Parameters.AddWithValue("season",filter.Season);
        cmd.Parameters.AddWithValue("filters",NpgsqlTypes.NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(filter,new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        AddPage(cmd,page,pageSize);
        return (await ReadAsync(cmd,token))!;
    }
}

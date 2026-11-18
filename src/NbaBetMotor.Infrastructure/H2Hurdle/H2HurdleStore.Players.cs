using NbaBetMotor.Infrastructure.H2Usage;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NbaBetMotor.Infrastructure.H2Hurdle;

public sealed partial class H2HurdleStore
{
    public async Task<JsonObject> PlayersAsync(Guid id,UsageFilter filter,int page,int pageSize,CancellationToken token)
    {
        ValidatePage(page,pageSize);
        await ValidateSourceAsync(id,filter,token);
        await using var cmd=source.CreateCommand();
        var selection=SelectionSql(cmd,id,filter);
        var grouping=GroupSql(filter);
        var bucket=filter.Bucket?.Trim();
        cmd.Parameters.AddWithValue("bucket",bucket ?? "");
        AddPage(cmd,page,pageSize);
        cmd.Parameters.AddWithValue("filters",NpgsqlTypes.NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(filter,new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var selected=string.IsNullOrEmpty(bucket) ? "SELECT * FROM matched" : "SELECT * FROM grouped WHERE bucket=@bucket";
        cmd.CommandText=$"""
            WITH {selection},{grouping},selected AS ({selected})
            SELECT jsonb_build_object('reportId',@id,'filters',@filters::jsonb,'page',@page,'pageSize',@size,
              'total',(SELECT count(*) FROM selected),
              'items',coalesce((SELECT jsonb_agg(to_jsonb(p) ORDER BY p."absoluteErrorSeconds" DESC,
                p.day DESC,p."gameId",p."teamId",p."playerId") FROM
                (SELECT day,season,game_id AS "gameId",team_id AS "teamId",team_name AS "teamName",
                  player_id AS "playerId",player_name AS "playerName",past_count AS "pastGames",
                  past_avg_seconds AS "pastMeanSeconds",usage_rank AS "usageRank",last_observed_day AS "lastObservedDay",
                  h1 AS "h1Seconds",margin,depth_first AS "depthFirst",starter,
                  prediction AS "predictionSeconds",actual AS "actualSeconds",error AS "errorSeconds",
                  abs(error) AS "absoluteErrorSeconds",
                  probability,conditional_mean AS "conditionalMeanSeconds",expected_seconds AS "expectedSeconds",
                  median_seconds AS "medianSeconds",p10_seconds AS "p10Seconds",p90_seconds AS "p90Seconds",
                  aux_supported AS "auxSupported",scenario_supported AS "scenarioSupported",scenario_count AS "scenarioCount",
                  fallback,
                  comparison_prediction AS "comparisonPredictionSeconds",
                  comparison_error AS "comparisonErrorSeconds",
                  CASE WHEN fallback THEN 'fallback' ELSE 'model' END AS "predictionSource"
                FROM selected ORDER BY abs(error) DESC,day DESC,game_id,team_id,player_id
                LIMIT @size OFFSET @offset) p),'[]'))::text
            """;
        return (await ReadAsync(cmd,token))!;
    }
}

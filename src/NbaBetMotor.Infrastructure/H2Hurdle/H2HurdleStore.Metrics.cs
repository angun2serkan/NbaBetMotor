using System.Text.Json;
using System.Text.Json.Nodes;
using Npgsql;
using NbaBetMotor.Infrastructure.H2Usage;

namespace NbaBetMotor.Infrastructure.H2Hurdle;

public sealed partial class H2HurdleStore
{
    public async Task<JsonObject> MetricsAsync(Guid id,UsageFilter filter,CancellationToken token)
    {
        await ValidateSourceAsync(id,filter,token);
        await using var cmd = source.CreateCommand();
        var selection=SelectionSql(cmd,id,filter,metrics:true);
        var grouping=GroupSql(filter);
        var label = filter.Grouping switch
        {
            "minutes" => "((g.bucket_order*@width)::text||'–'||least(48,(g.bucket_order+1)*@width)::text||' dk')",
            "rank" => "(g.bucket_order::text||'. sıra')",
            _ => "('İlk '||g.bucket_order::text||' oyuncu')"
        };
        cmd.Parameters.AddWithValue("filters",NpgsqlTypes.NpgsqlDbType.Jsonb,
            JsonSerializer.Serialize(filter,new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        cmd.CommandText=$"""
            WITH {selection},{grouping},
            observations AS MATERIALIZED (
              SELECT * FROM grouped
              UNION ALL SELECT m.*,'__summary',-1 FROM matched m),
            stats AS (
              SELECT bucket,bucket_order,count(*) AS n,count(DISTINCT game_id) AS games,
                count(DISTINCT player_id) AS unique_players,
                avg(prediction) AS prediction,avg(actual) AS actual,
                avg(abs(error)) AS mae,avg(error) AS bias,avg(error*error) AS mse,
                count(*) FILTER(WHERE error>0)::numeric/count(*) AS over_rate,
                count(*) FILTER(WHERE error<0)::numeric/count(*) AS under_rate,
                count(*) FILTER(WHERE error=0)::numeric/count(*) AS exact_rate,
                avg(error) FILTER(WHERE error>0) AS over_mean,
                avg(-error) FILTER(WHERE error<0) AS under_mean,
                count(*) FILTER(WHERE fallback) AS fallbacks,
                avg(comparison_prediction) AS c_prediction,avg(abs(comparison_error)) AS c_mae,
                avg(comparison_error) AS c_bias,avg(comparison_error*comparison_error) AS c_mse,
                count(*) FILTER(WHERE comparison_error>0)::numeric/count(*) AS c_over_rate,
                count(*) FILTER(WHERE comparison_error<0)::numeric/count(*) AS c_under_rate,
                count(*) FILTER(WHERE comparison_error=0)::numeric/count(*) AS c_exact_rate,
                avg(comparison_error) FILTER(WHERE comparison_error>0) AS c_over_mean,
                avg(-comparison_error) FILTER(WHERE comparison_error<0) AS c_under_mean,
                count(*) FILTER(WHERE comparison_fallback) AS c_fallbacks,
                avg(abs(comparison_error)-abs(error)) AS gain,
                {AuxiliaryStats()}, {AuxiliaryStats(true)}
              FROM observations GROUP BY bucket,bucket_order),
            game_sums AS (
              SELECT bucket,game_id,count(*) AS n,sum(error)::float8 AS bias,
                sum(abs(error))::float8 AS mae,
                sum(abs(comparison_error)-abs(error))::float8 AS gain
              FROM observations GROUP BY bucket,game_id),
            uncertainty AS (
              SELECT s.bucket,CASE WHEN s.games>1 THEN
                1.95996398454*sqrt(s.games::float8/(s.games-1)*
                  sum(power(a.bias-a.n*s.bias::float8,2)))/s.n END AS bias_width,
                CASE WHEN s.games>1 THEN
                1.95996398454*sqrt(s.games::float8/(s.games-1)*
                  sum(power(a.mae-a.n*s.mae::float8,2)))/s.n END AS mae_width,
                CASE WHEN s.games>1 AND @hasCompare THEN
                1.95996398454*sqrt(s.games::float8/(s.games-1)*
                  sum(power(a.gain-a.n*s.gain::float8,2)))/s.n END AS gain_width
              FROM stats s JOIN game_sums a USING(bucket)
              GROUP BY s.bucket,s.games,s.n,s.bias,s.mae,s.gain),
            probability_bins AS (
              SELECT bucket,least(9,floor(probability*10)::int) AS bin,count(*) AS n,
                avg(probability) AS probability,avg((actual>0)::int) AS played
              FROM observations WHERE probability IS NOT NULL GROUP BY bucket,bin),
            calibration AS (
              SELECT bucket,jsonb_agg(jsonb_build_object('key','p'||bin,'label',
                (bin*10)::text||'–'||((bin+1)*10)::text||'%', 'players',n,
                'meanProbability',probability,'playedRate',played) ORDER BY bin) AS bins
              FROM probability_bins GROUP BY bucket),
            results AS (
              SELECT g.bucket,g.bucket_order,
                {MetricJson()} || jsonb_build_object(
                  'comparison',CASE WHEN @hasCompare THEN {MetricJson(true)} ELSE NULL END,
                  'gainSeconds',g.gain,'low95GainSeconds',g.gain-u.gain_width,
                  'high95GainSeconds',g.gain+u.gain_width,'calibration',coalesce(cb.bins,'[]')) AS metrics
              FROM stats g JOIN uncertainty u USING(bucket) LEFT JOIN calibration cb USING(bucket))
            SELECT jsonb_build_object('reportId',@id,'filters',@filters::jsonb,
              'summary',coalesce((SELECT metrics FROM results WHERE bucket='__summary'),
                jsonb_build_object('players',0,'games',0,'uniquePlayers',0,'maeSeconds',NULL,
                  'overRate',NULL,'underRate',NULL,'exactRate',NULL,'fallbackPlayers',0)),
              'coverage',jsonb_build_object('candidatePlayers',(SELECT count(*) FROM eligible),
                'availablePlayers',(SELECT count(*) FROM available),'matchedPlayers',(SELECT count(*) FROM matched)),
              'groups',coalesce((SELECT jsonb_agg(metrics || jsonb_build_object('key',bucket,
                'label',CASE WHEN bucket='unknown' THEN 'Geçmişi yok' ELSE {label} END) ORDER BY bucket_order)
                FROM results g WHERE bucket<>'__summary'),'[]'))::text
            """;
        var result=(await ReadAsync(cmd,token))!;
        result["auxiliary"]=result["summary"]?["auxiliary"]?.DeepClone();
        result["calibration"]=result["summary"]?["calibration"]?.DeepClone();
        return result;
    }

    private static string AuxiliaryStats(bool comparison=false)
    {
        var p=comparison ? "c_" : "";
        return $"""
            count({p}probability) AS {p}probability_players,
            count({p}expected_seconds) AS {p}expected_players,
            avg(abs({p}expected_seconds-actual)) AS {p}expected_mae,
            count({p}median_seconds) AS {p}median_players,
            avg(abs({p}median_seconds-actual)) AS {p}median_mae,
            count(*) FILTER(WHERE {p}probability IS NOT NULL AND actual>0) AS {p}played_players,
            avg(power({p}probability-(actual>0)::int,2)) AS {p}brier,
            avg(CASE WHEN {p}probability IS NOT NULL THEN CASE WHEN actual>0 THEN
              -ln(greatest(1e-12,least(1-1e-12,{p}probability))) ELSE
              -ln(1-greatest(1e-12,least(1-1e-12,{p}probability))) END END) AS {p}log_loss,
            count(*) FILTER(WHERE {p}conditional_mean IS NOT NULL AND actual>0) AS {p}conditional_players,
            avg(abs({p}conditional_mean-actual)) FILTER(WHERE actual>0) AS {p}conditional_mae,
            count(*) FILTER(WHERE {p}p10_seconds IS NOT NULL AND {p}p90_seconds IS NOT NULL) AS {p}interval_players,
            avg((actual BETWEEN {p}p10_seconds AND {p}p90_seconds)::int)
              FILTER(WHERE {p}p10_seconds IS NOT NULL AND {p}p90_seconds IS NOT NULL) AS {p}interval_coverage,
            avg({p}p90_seconds-{p}p10_seconds) AS {p}interval_width
            """;
    }

    private static string AuxiliaryJson(bool comparison=false)
    {
        var p=comparison ? "c_" : "";
        return $"""
            jsonb_build_object('players',g.{p}probability_players,'playedPlayers',g.{p}played_players,
              'brierScore',g.{p}brier,'logLoss',g.{p}log_loss,
              'expectedPlayers',g.{p}expected_players,'expectedMaeSeconds',g.{p}expected_mae,
              'medianPlayers',g.{p}median_players,'medianMaeSeconds',g.{p}median_mae,'conditionalPlayers',g.{p}conditional_players,
              'conditionalMaeSeconds',g.{p}conditional_mae,'intervalPlayers',g.{p}interval_players,
              'intervalCoverage',g.{p}interval_coverage,'meanIntervalWidthSeconds',g.{p}interval_width)
            """;
    }

    private static string MetricJson(bool comparison=false)
    {
        var p=comparison ? "c_" : "";
        var intervals=comparison ? "NULL" : "g.bias-u.bias_width";
        var high=comparison ? "NULL" : "g.bias+u.bias_width";
        var lowMae=comparison ? "NULL" : "CASE WHEN u.mae_width IS NOT NULL THEN greatest(0,g.mae-u.mae_width) END";
        var highMae=comparison ? "NULL" : "g.mae+u.mae_width";
        return $"""
            jsonb_build_object('players',g.n,'games',g.games,'uniquePlayers',g.unique_players,
              'maeSeconds',g.{p}mae,'biasSeconds',g.{p}bias,'rmseSeconds',sqrt(g.{p}mse),
              'overRate',g.{p}over_rate,'underRate',g.{p}under_rate,'exactRate',g.{p}exact_rate,
              'overMeanSeconds',g.{p}over_mean,'underMeanSeconds',g.{p}under_mean,
              'meanPredictionSeconds',g.{p}prediction,'meanActualSeconds',g.actual,
              'fallbackPlayers',g.{p}fallbacks,'low95BiasSeconds',{intervals},'high95BiasSeconds',{high},
              'low95MaeSeconds',{lowMae},'high95MaeSeconds',{highMae},'auxiliary',{AuxiliaryJson(comparison)})
            """;
    }
}

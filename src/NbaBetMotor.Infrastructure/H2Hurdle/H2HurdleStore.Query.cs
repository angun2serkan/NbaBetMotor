using Npgsql;
using NbaBetMotor.Infrastructure.H2Usage;

namespace NbaBetMotor.Infrastructure.H2Hurdle;

public sealed partial class H2HurdleStore
{
    private static string SelectionSql(NpgsqlCommand cmd,Guid id,UsageFilter f,bool metrics=false)
    {
        cmd.Parameters.AddWithValue("id",id);
        cmd.Parameters.AddWithValue("source",f.SourceId);
        cmd.Parameters.AddWithValue("compare",f.CompareSourceId ?? 0);
        cmd.Parameters.AddWithValue("hasCompare",f.CompareSourceId is not null);
        cmd.Parameters.AddWithValue("window",f.Window);
        cmd.Parameters.AddWithValue("width",f.WidthMinutes);
        var clauses = new List<string> { "r.run_id=p.source_usage_id" };
        void Clause(string sql,string name,object? value)
        {
            if (value is null) return;
            clauses.Add(sql);
            cmd.Parameters.AddWithValue(name,value);
        }
        Clause("r.season=@season","season",f.Season==0 ? null : f.Season);
        Clause("r.team_id=@team","team",f.TeamId==0 ? null : f.TeamId);
        Clause("w.past_avg_seconds>=@minMean*60","minMean",f.MinMeanMinutes);
        Clause(f.MaxMeanMinutes==48 ? "w.past_avg_seconds<=@maxMean*60" : "w.past_avg_seconds<@maxMean*60",
            "maxMean",f.MaxMeanMinutes);
        Clause("r.h1>=@minH1*60","minH1",f.MinH1Minutes);
        Clause("r.h1<=@maxH1*60","maxH1",f.MaxH1Minutes);
        Clause("abs(r.margin)>=@minMargin","minMargin",f.MinAbsMargin);
        Clause("abs(r.margin)<=@maxMargin","maxMargin",f.MaxAbsMargin);
        Clause("w.past_count>=@history","history",f.MinHistory==0 ? null : f.MinHistory);
        if (f.Depth!="all") clauses.Add(f.Depth=="unknown" ? "r.depth_first IS NULL" :
            f.Depth=="first" ? "r.depth_first IS TRUE" : "r.depth_first IS FALSE");
        if (f.Starter!="all") clauses.Add(f.Starter=="unknown" ? "r.starter IS NULL" :
            f.Starter=="yes" ? "r.starter IS TRUE" : "r.starter IS FALSE");
        if (f.PredictionSource!="all") clauses.Add(f.PredictionSource=="fallback" ? "f.fallback" : "NOT f.fallback");
        if (f.Search?.Trim() is { Length:>0 } search)
            Clause("(strpos(lower(r.player_name),lower(@search))>0 OR r.player_id::text=@search)","search",search);
        var value = f.Stage=="raw" ? "f.raw" : "f.allocated::numeric";
        var comparison = f.Stage=="raw" ? "c.raw" : "c.allocated::numeric";
        var columns=metrics ? "r.game_id,r.player_id,r.actual,w.past_avg_seconds,w.usage_rank" :
            "r.*,w.past_count,w.past_avg_seconds,w.usage_rank,w.last_observed_day";
        return $"""
            eligible AS MATERIALIZED (
              SELECT {columns},
                {value} AS prediction,{comparison} AS comparison_prediction,
                f.fallback,c.fallback AS comparison_fallback,
                f.probability,f.conditional_mean,f.expected_seconds,f.median_seconds,f.p10_seconds,f.p90_seconds,
                f.aux_supported,f.scenario_supported,f.scenario_count,
                c.probability AS c_probability,c.conditional_mean AS c_conditional_mean,
                c.p10_seconds AS c_p10_seconds,c.p90_seconds AS c_p90_seconds,
                c.expected_seconds AS c_expected_seconds,c.median_seconds AS c_median_seconds
              FROM ml.h2_published_hurdle_reports pr JOIN ml.h2_hurdle_runs p ON p.id=pr.run_id
              JOIN ml.h2_hurdle_methods s ON s.run_id=p.id AND s.source_id=@source
              JOIN ml.h2_hurdle_rows f ON f.run_id=p.id AND f.model=s.model AND f.method_id=s.method_id
              JOIN ml.h2_usage_rows r ON r.run_id=f.source_usage_id AND r.row_id=f.row_id
              JOIN ml.h2_usage_windows w ON w.run_id=r.run_id AND w.row_id=r.row_id AND w.history_window=@window
              LEFT JOIN ml.h2_hurdle_methods cs ON cs.run_id=p.id AND cs.source_id=@compare
              LEFT JOIN ml.h2_hurdle_rows c ON c.run_id=f.run_id AND c.row_id=f.row_id
                AND c.model=cs.model AND c.method_id=cs.method_id
              WHERE pr.id=@id AND {string.Join(" AND ",clauses)}),
            available AS MATERIALIZED (SELECT * FROM eligible WHERE prediction IS NOT NULL),
            matched AS MATERIALIZED (
              SELECT *,prediction-actual AS error,comparison_prediction-actual AS comparison_error
              FROM available WHERE NOT @hasCompare OR comparison_prediction IS NOT NULL)
            """;
    }

    private static string GroupSql(UsageFilter f)
    {
        if (f.Grouping=="minutes")
            return """
                grouped AS (
                  SELECT *,CASE WHEN past_avg_seconds IS NULL THEN 'unknown'
                    ELSE 'm'||least(floor(past_avg_seconds/(@width*60))::int,ceil(48.0/@width)::int-1)::text END AS bucket,
                    CASE WHEN past_avg_seconds IS NULL THEN 10000 ELSE
                      least(floor(past_avg_seconds/(@width*60))::int,ceil(48.0/@width)::int-1) END AS bucket_order
                  FROM matched)
                """;
        if (f.Grouping=="rank")
            return """
                grouped AS (SELECT *,CASE WHEN usage_rank IS NULL THEN 'unknown' ELSE 'r'||usage_rank::text END AS bucket,
                    coalesce(usage_rank,10000) AS bucket_order FROM matched)
                """;
        return """
            grouped AS (
              SELECT m.*,'t'||k::text AS bucket,k AS bucket_order FROM matched m
              CROSS JOIN LATERAL generate_series(m.usage_rank,(SELECT max(usage_rank) FROM matched)) k
              UNION ALL
              SELECT m.*,'unknown',10000 FROM matched m WHERE usage_rank IS NULL)
            """;
    }
}

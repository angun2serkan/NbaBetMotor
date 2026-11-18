using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyHurdleExperiments(HttpClient client,string connection)
    {
        const string index="/api/models/h2-minutes/hurdles";
        var id=Guid.NewGuid();
        var child=Guid.NewGuid();
        var path=$"{index}/{id}";
        Check((int)(await Get<JsonObject>(client,index))["total"]! == 0,"Unseeded R14 model report exists.");
        Check((await Get<JsonObject>(client,index+"/progress"))["run"] == null,"Unseeded hurdle progress exists.");
        await using var db=new NpgsqlConnection(connection);
        await db.OpenAsync();
        async Task Seed(string sql)
        {
            await using var cmd=new NpgsqlCommand(sql,db);
            cmd.Parameters.AddWithValue("id",id);
            cmd.Parameters.AddWithValue("child",child);
            await cmd.ExecuteNonQueryAsync();
        }
        await Seed("""
            INSERT INTO ml.h2_hurdle_runs(id,source_tuning_id,source_usage_id,settings,status,total_units,unit_label)
            SELECT @id,t.id,u.id,'{}','running',2,'gün' FROM ml.h2_tuning_runs t CROSS JOIN ml.h2_usage_runs u LIMIT 1;
            INSERT INTO ml.h2_hurdle_reports(id,run_id,title,document)
            VALUES(@id,@id,'R14 model fixture','{"summary":"Olasılık ve süre","scope":{},"defaultSourceId":1,"compareSourceId":2}'),
            (@child,@id,'R14 alt deney','{"summary":"Çekirdek","scope":{},"defaultSourceId":2}');
            INSERT INTO ml.h2_hurdle_methods VALUES
            (@id,1,'ridge','hurdle_role_both','Ridge iki aşamalı','{"stages":["raw","allocated"]}'),
            (@id,2,'ridge','single_core','Ridge çekirdek','{"stages":["raw","allocated"]}');
            INSERT INTO ml.h2_hurdle_rows(run_id,source_usage_id,model,method_id,row_id,raw,allocated,fallback,
              probability,conditional_mean,expected_seconds,median_seconds,p10_seconds,p90_seconds,
              aux_supported,scenario_supported,scenario_count)
            SELECT @id,source_usage_id,'ridge',method_id,row_id,
              CASE WHEN row_id=1 THEN 480 WHEN row_id=2 THEN 120 ELSE 600 END,
              CASE WHEN row_id=1 THEN 500 WHEN row_id=2 THEN 100 ELSE 600 END,row_id=6,
              CASE WHEN method_id='single_core' THEN NULL WHEN row_id=6 THEN .25 WHEN row_id=2 THEN .2 ELSE .8 END,
              CASE WHEN method_id='single_core' OR row_id IN(2,6) THEN NULL ELSE 600 END,
              CASE WHEN method_id='single_core' OR row_id IN(2,6) THEN NULL ELSE 480 END,
              CASE WHEN method_id='hurdle_role_both' AND row_id=1 THEN 500 END,
              CASE WHEN method_id='hurdle_role_both' AND row_id=1 THEN 300 END,
              CASE WHEN method_id='hurdle_role_both' AND row_id=1 THEN 900 END,
              method_id='hurdle_role_both' AND row_id NOT IN(2,6),
              method_id='hurdle_role_both' AND row_id=1,
              CASE WHEN method_id='hurdle_role_both' AND row_id=1 THEN 256 ELSE 0 END
            FROM ml.h2_hurdle_runs CROSS JOIN unnest(ARRAY['single_core','hurdle_role_both']) method_id
              CROSS JOIN generate_series(1,6) row_id WHERE id=@id;
            INSERT INTO ml.h2_hurdle_calibration VALUES
            (@id,'ridge','hurdle_role_both','2025-01-05',
              '{"season":2025,"trainLastDay":"2025-01-04","trainPlayers":100,"calibrationLastDay":"2025-01-03","calibrationPlayers":50,"selectedSettings":{"scale":1}}');
            """);
        Check((int)(await Get<JsonObject>(client,index))["total"]! == 0,"Staged hurdle reports leaked.");
        await Error(client,HttpMethod.Get,$"/api/reports/{id}",HttpStatusCode.NotFound);
        foreach (var suffix in new[]{"options","metrics?sourceId=1","players?sourceId=1","timeline?sourceId=1"})
            await Error(client,HttpMethod.Get,path+"/"+suffix,HttpStatusCode.NotFound);
        await Seed("UPDATE ml.h2_hurdle_runs SET status='completed',completed_units=total_units WHERE id=@id");
        Check((int)(await Get<JsonObject>(client,index))["total"]! == 1,"Main hurdle report list duplicated child experiments.");
        Check((string?)(await Get<JsonObject>(client,$"/api/reports/{child}"))["reportType"]=="h2_minutes_hurdle",
            "Child report did not resolve its parent run.");
        var options=await Get<JsonObject>(client,$"{index}/{child}/options");
        Check(options["experiments"]!.AsArray().Count==2 && (int)options["defaults"]!["sourceId"]! ==2,
            "Child report options lost common methods or its default.");
        var data=await Get<JsonObject>(client,path+"/metrics?sourceId=1&compareSourceId=2&stage=raw");
        Check((int)data["summary"]!["players"]! ==6 && (double)data["summary"]!["maeSeconds"]! ==40,
            "Hurdle metrics changed player coverage or MAE.");
        var aux=data["auxiliary"]!;
        Check((int)aux["players"]! ==6 && (int)aux["conditionalPlayers"]! ==4,
            "Partial classification and conditional support were incorrectly combined.");
        Check(Math.Abs((double)aux["brierScore"]!-(5*.04+.75*.75)/6)<1e-12 &&
              Math.Abs((double)aux["logLoss"]!+(5*Math.Log(.8)+Math.Log(.25))/6)<1e-12,
            "Hurdle probability scores are incorrect.");
        Check((int)aux["intervalPlayers"]! ==1 && (double)aux["intervalCoverage"]! ==1 &&
              (double)aux["meanIntervalWidthSeconds"]! ==600,"Hurdle interval support or coverage mismatch.");
        Check((int)aux["expectedPlayers"]! ==4 && (double)aux["expectedMaeSeconds"]! ==120 &&
              (int)aux["medianPlayers"]! ==1 && (double)aux["medianMaeSeconds"]! ==100,
            "Expected and median scores lost their distinct support or outputs.");
        Check((int)data["summary"]!["comparison"]!["auxiliary"]!["players"]! ==0,
            "Single-stage baseline manufactured probability outputs.");
        Check(data["calibration"]!.AsArray().Sum(x=>(int)x!["players"]!)==6,"Calibration bin denominator mismatch.");
        var players=await Get<JsonObject>(client,path+"/players?sourceId=1&maxH1Minutes=0");
        var partial=players["items"]!.AsArray().Single()!;
        Check((int)players["total"]! ==1 && partial["probability"]!=null && partial["conditionalMeanSeconds"]==null &&
            (bool)partial["auxSupported"]! ==false,"Partial probability support or H1=0 player disappeared.");
        var fallback=await Get<JsonObject>(client,path+"/players?sourceId=1&predictionSource=fallback");
        Check((int)fallback["total"]! ==1 && (double)fallback["items"]![0]!["probability"]! ==.25 &&
              fallback["items"]![0]!["conditionalMeanSeconds"]==null,
            "B2 point fallback discarded genuine independently supported classification.");
        var baselineFallback=await Get<JsonObject>(client,path+"/players?sourceId=2&predictionSource=fallback");
        Check(baselineFallback["items"]![0]!["probability"]==null,"B2 point was converted into a baseline probability.");
        var timeline=await Get<JsonObject>(client,path+"/timeline?sourceId=1&season=2025&pageSize=1");
        Check((int)timeline["total"]! ==1 && (string?)timeline["items"]![0]!["trainLastDay"]=="2025-01-04",
            "Hurdle chronology timeline lost prior cutoffs.");
        Check((int)(await Get<JsonObject>(client,path+"/timeline?sourceId=1&season=2026"))["total"]! ==0,
            "Timeline season filter ignored.");
        await Error(client,HttpMethod.Get,path+"/metrics?sourceId=99",HttpStatusCode.NotFound);
        await Error(client,HttpMethod.Get,path+"/timeline?sourceId=1&page=0",HttpStatusCode.BadRequest);
        await Error(client,HttpMethod.Get,path+"/metrics?sourceId=1&window=7",HttpStatusCode.BadRequest);
        await Seed("UPDATE ml.h2_hurdle_rows SET probability=1 WHERE run_id=@id AND method_id='hurdle_role_both' AND row_id=2");
        var extreme=await Get<JsonObject>(client,path+"/metrics?sourceId=1");
        Check(Math.Abs((double)extreme["auxiliary"]!["logLoss"]!+
            (4*Math.Log(.8)+Math.Log(.25)+Math.Log(1-(1-1e-12)))/6)<1e-10,
            "Extreme probability clipping differs between API and publication metrics.");
    }
}

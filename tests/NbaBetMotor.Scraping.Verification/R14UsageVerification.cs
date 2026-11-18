using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyUsageArchive(HttpClient client,string connection)
    {
        const string index="/api/models/h2-minutes/usage";
        var id=Guid.NewGuid();
        var path=$"{index}/{id}";
        Check((int)(await Get<JsonObject>(client,index))["total"]! == 0,"Unseeded R14 report exists.");
        Check((await Get<JsonObject>(client,index+"/progress"))["run"] == null,"Unseeded R14 progress exists.");
        await using var db=new NpgsqlConnection(connection);
        await db.OpenAsync();
        async Task Seed(string sql)
        {
            await using var cmd=new NpgsqlCommand(sql,db);
            cmd.Parameters.AddWithValue("id",id);
            await cmd.ExecuteNonQueryAsync();
        }
        await Seed("""
            INSERT INTO ml.h2_usage_runs(id,settings,status,completed_units,total_units,unit_label)
            VALUES(@id,'{}','running',1,2,'kaynak');
            INSERT INTO ml.h2_usage_reports(id,title,document)
            VALUES(@id,'R14 fixture','{"summary":"Süre ve hata","defaultSourceId":1}');
            INSERT INTO ml.h2_usage_rows
            (run_id,row_id,game_id,team_id,player_id,season,day,actual,h1,margin,depth_first,starter,player_name,team_name)
            VALUES
            (@id,1,7,10,101,2025,'2025-01-05',600,600,3,true,true,'A','Takım A'),
            (@id,2,7,10,102,2025,'2025-01-05',0,0,3,false,false,'B','Takım A'),
            (@id,3,7,10,103,2025,'2025-01-05',600,600,3,true,true,'C','Takım A'),
            (@id,4,8,20,104,2026,'2025-11-05',600,600,-21,null,null,'D','Takım B'),
            (@id,5,8,20,105,2026,'2025-11-05',600,600,-21,false,false,'E','Takım B'),
            (@id,6,8,20,106,2026,'2025-11-05',600,null,-21,false,false,'F','Takım B');
            INSERT INTO ml.h2_usage_windows
            SELECT @id,row_id,w,CASE WHEN row_id=6 THEN 0 ELSE 7 END,
                CASE WHEN row_id IN(1,3) THEN 14700 WHEN row_id=4 THEN 6300 ELSE 0 END,
                CASE WHEN row_id IN(1,3) THEN 2100 WHEN row_id=4 THEN 900 WHEN row_id=6 THEN NULL ELSE 0 END,
                CASE WHEN row_id IN(1,3,4) THEN 1 WHEN row_id=2 THEN 3 WHEN row_id=6 THEN NULL ELSE 2 END,
                CASE WHEN row_id=6 THEN NULL::date ELSE '2025-01-01'::date END
            FROM ml.h2_usage_rows CROSS JOIN unnest(ARRAY[0,5,10,20]) w WHERE run_id=@id;
            INSERT INTO ml.h2_usage_sources(run_id,source_id,key,study,model,variant,label,metadata)
            VALUES(@id,1,'r13/catboost/core/tuned','R13','catboost','tuned','CatBoost','{"stages":["raw","allocated"]}'),
            (@id,2,'r09/ridge/q4','R09','ridge','q4','Ridge','{"stages":["raw"]}');
            INSERT INTO ml.h2_usage_forecasts VALUES
            (@id,1,1,480,500,false),(@id,1,2,0.0000000000000000000000000001,0,false),
            (@id,1,3,720,700,false),(@id,1,4,600,600,false),(@id,1,5,NULL,NULL,false),(@id,1,6,600,600,true),
            (@id,2,1,600,NULL,false),(@id,2,2,0,NULL,false),(@id,2,3,NULL,NULL,false),
            (@id,2,4,600,NULL,false),(@id,2,5,600,NULL,false),(@id,2,6,720,NULL,false);
            """);
        Check((int)(await Get<JsonObject>(client,index))["total"]! == 0,"Staged R14 report leaked.");
        await Error(client,HttpMethod.Get,$"/api/reports/{id}",HttpStatusCode.NotFound);
        await Error(client,HttpMethod.Get,path+"/options",HttpStatusCode.NotFound);
        await Error(client,HttpMethod.Get,path+"/metrics?sourceId=1",HttpStatusCode.NotFound);
        await Error(client,HttpMethod.Get,path+"/players?sourceId=1",HttpStatusCode.NotFound);
        await Seed("UPDATE ml.h2_usage_runs SET status='completed',completed_units=total_units WHERE id=@id");
        var options=await Get<JsonObject>(client,path+"/options");
        Check(options["experiments"]!.AsArray().Count == 2 && (int)options["defaults"]!["sourceId"]! == 1,
            "R14 source catalogue/default mismatch.");
        Check(options["teams"]!.AsArray().Count == 2,"R14 source teams missing.");
        Check((string?)(await Get<JsonObject>(client,$"/api/reports/{id}"))["reportType"] == "h2_minutes_usage",
            "R14 Reports detail handler mismatch.");
        var titles=await Get<JsonObject>(client,"/api/reports?pageSize=100");
        Check(titles["items"]!.AsArray().Any(r => (Guid)r!["id"]! == id),"R14 missing from Reports.");
        var metrics=await Get<JsonObject>(client,path+"/metrics?sourceId=1&stage=raw");
        var summary=metrics["summary"]!;
        Check((int)summary["players"]! == 5 && (int)metrics["coverage"]!["candidatePlayers"]! == 6,
            "R14 unavailable forecasts changed denominator.");
        Check(Math.Abs((double)summary["underRate"]!-.2)<1e-12 &&
            Math.Abs((double)summary["overRate"]!-.4)<1e-12 && Math.Abs((double)summary["exactRate"]!-.4)<1e-12,
            "R14 source numeric precision was rounded before classification.");
        Check(Math.Abs((double)summary["maeSeconds"]!-48)<1e-10 && (int)summary["fallbackPlayers"]! == 1,
            "R14 MAE or fallback count mismatch.");
        Check(summary["low95MaeSeconds"] != null,"R14 MAE uncertainty missing for multiple games.");
        var oneGame=await Get<JsonObject>(client,path+"/metrics?sourceId=1&stage=raw&starter=yes");
        Check(oneGame["summary"]!["low95MaeSeconds"] == null && oneGame["summary"]!["high95MaeSeconds"] == null,
            "R14 manufactured a confidence bound for one game.");
        var compared=await Get<JsonObject>(client,path+"/metrics?sourceId=1&compareSourceId=2&stage=raw");
        Check((int)compared["summary"]!["players"]! == 4 && (int)compared["coverage"]!["availablePlayers"]! == 5,
            "R14 comparison did not use common player-game intersection.");
        Check(Math.Abs((double)compared["summary"]!["gainSeconds"]!)<1e-10,"R14 paired gain orientation mismatch.");
        var rank=await Get<JsonObject>(client,path+"/metrics?sourceId=1&stage=raw&grouping=topk");
        Check((int)rank["groups"]!.AsArray().Single(r => (string?)r!["key"] == "t1")!["players"]! == 3,
            "R14 equal-rank players incorrectly truncated in top-k.");
        var detail=await Get<JsonObject>(client,path+"/players?sourceId=1&stage=raw&grouping=topk&bucket=t1&pageSize=1");
        Check((int)detail["total"]! == 3 && detail["items"]!.AsArray().Count == 1,
            "R14 selected group player paging mismatch.");
        Check((int)(await Get<JsonObject>(client,path+"/players?sourceId=1&stage=raw&bucket=unknown"))["total"]! == 1,
            "R14 unknown history disappeared.");
        foreach (var window in new[]{0,5,10,20})
            Check((int)(await Get<JsonObject>(client,path+$"/metrics?sourceId=1&stage=raw&window={window}"))["summary"]!["players"]! == 5,
                "R14 window selection mismatch.");
        Check((int)(await Get<JsonObject>(client,path+"/metrics?sourceId=1&stage=raw&depth=unknown"))["summary"]!["players"]! == 1,
            "R14 unknown depth filter mismatch.");
        Check((int)(await Get<JsonObject>(client,path+"/metrics?sourceId=1&stage=raw&predictionSource=fallback"))["summary"]!["players"]! == 1,
            "R14 fallback filter mismatch.");
        Check((int)(await Get<JsonObject>(client,path+"/metrics?sourceId=1&stage=raw&minMeanMinutes=32"))["summary"]!["players"]! == 2,
            "R14 past-minute range mismatch.");
        var empty=await Get<JsonObject>(client,path+"/metrics?sourceId=1&stage=raw&minAbsMargin=100");
        Check((int)empty["summary"]!["players"]! == 0 && empty["summary"]!["maeSeconds"] == null,
            "R14 empty result presented as zero error.");
        await Error(client,HttpMethod.Get,path+"/metrics?sourceId=2&stage=allocated",HttpStatusCode.BadRequest);
        await Error(client,HttpMethod.Get,path+"/metrics?sourceId=1&compareSourceId=2",HttpStatusCode.BadRequest);
        await Error(client,HttpMethod.Get,path+"/metrics?sourceId=1&window=7",HttpStatusCode.BadRequest);
        await Error(client,HttpMethod.Get,path+"/metrics?sourceId=1&widthMinutes=0",HttpStatusCode.BadRequest);
        await Error(client,HttpMethod.Get,path+"/metrics?sourceId=1&minMeanMinutes=50",HttpStatusCode.BadRequest);
        await Error(client,HttpMethod.Get,path+"/players?sourceId=1&bucket=r1",HttpStatusCode.BadRequest);
        await Error(client,HttpMethod.Get,path+"/players?sourceId=1&pageSize=101",HttpStatusCode.BadRequest);
    }
}

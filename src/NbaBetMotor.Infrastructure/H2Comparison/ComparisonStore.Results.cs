using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace NbaBetMotor.Infrastructure.H2Comparison;

public sealed partial class ComparisonStore
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");
    private static readonly Dictionary<string,string> ModelNames = new()
        {["ridge"]="Ridge",["random_forest"]="Random Forest",["catboost"]="CatBoost",["ebm"]="EBM"};

    private static string Narrative(JsonObject summary,string? focus)
    {
        var models=summary["models"]!.AsArray().OfType<JsonObject>().Where(m=>m["maeSeconds"]!=null)
            .OrderBy(m=>(double)m["maeSeconds"]!).ToArray();
        if (models.Length==0) return "Seçilen koşullarda dört modelin de tahmin verdiği ortak oyuncu-maç bulunmuyor.";
        var m=focus==null ? models[0] : models.Single(m=>(string?)m["model"]==focus);
        string F(string field)=>((double)m[field]!).ToString("N2",Turkish);
        var count=((int)summary["common"]!).ToString("N0",Turkish);
        var name=ModelNames[(string)m["model"]!];
        var label=focus==null ? "ölçülen en düşük ortalama mutlak hatayı verdi" : "ortalama mutlak hata verdi";
        var text=$"{count} ortak oyuncu-maçta {name}, {F("maeSeconds")} saniyeyle {label}.";
        if ((string?)summary["baseline"]==(string?)summary["variant"]) return text+" Bu sürüm, ek bilgilerin katkısını ölçmek için kullanılan başlangıç tahminidir.";
        double gain=(double)m["gainSeconds"]!;
        text+=$" Seçilen girdiler bu modelin hatasını başlangıca göre {Math.Abs(gain).ToString("N2",Turkish)} saniye {(gain>=0 ? "azalttı" : "artırdı")}.";
        if (m["low95Seconds"]!=null && m["high95Seconds"]!=null)
        {
            text+=$" Kazanımın maç bazında %95 aralığı {F("low95Seconds")} ile {F("high95Seconds")} saniye.";
            if ((double)m["low95Seconds"]!<=0 && (double)m["high95Seconds"]!>=0) text+=" Bu örneklemde kazanımın yönü belirsiz.";
        }
        return text;
    }

    private static string LongMinutesNarrative(JsonObject model)
    {
        if (model["longMinutes"]?["actual18Plus"] is not JsonObject cohort || (int)cohort["count"]! == 0)
            return " Bu seçimde H2’de en az 18 dakika oynayan ortak oyuncu-maç bulunmuyor.";
        var text= model["incrementalGainSeconds"] is JsonNode gain
            ? $" Bir önceki girdi sürümüne göre hata {Math.Abs((double)gain).ToString("N2",Turkish)} saniye {((double)gain>=0 ? "azaldı" : "arttı")}."
            : "";
        return text+$" H2’de en az 18 dakika oynayan {((int)cohort["count"]!).ToString("N0",Turkish)} oyuncu-maçın " +
               $"{((int)cohort["under180Count"]!).ToString("N0",Turkish)} tanesinde {ModelNames[(string)model["model"]!]} en az 3 dakika eksik tahmin yaptı " +
               $"(%{(100*(double)cohort["under180Rate"]!).ToString("N1",Turkish)}).";
    }

    private const string CellMatch = "run_id=@id AND step=@step AND variant=@variant AND season=@year AND player_group=@grp AND band=@band AND side=@side";
    public async Task<JsonObject> Summary(Guid id,ComparisonFilter filter,CancellationToken ct,string? focus=null)
    {
        var f=Validate(filter);
        await RequirePublished(id,f.Step,ct);
        var result=await One($"SELECT metrics::text FROM ml.h2_comparison_cells WHERE {CellMatch}",ct,Args(id,f)) ??
            new JsonObject { ["eligible"]=0,["common"]=0,["games"]=0,["models"]=new JsonArray(),["references"]=new JsonArray() };
        result["step"]=f.Step;
        result["variant"]=f.Variant;
        result["baseline"]=Variants[f.Step][0];
        result["variants"]=JsonSerializer.SerializeToNode(Variants[f.Step]);
        var narrative=Narrative(result,focus);
        var ranked=result["models"]!.AsArray().OfType<JsonObject>()
            .Where(m=>m["maeSeconds"]!=null).OrderBy(m=>(double)m["maeSeconds"]!).ToArray();
        var model=focus ?? (ranked.Length==0 ? null : (string?)ranked[0]["model"]);
        var links=await One("""
            SELECT coalesce(jsonb_object_agg(model,id),'{}')::text FROM ml.h2_comparison_reports
            WHERE run_id=@id AND step=@step AND variant=@variant
            """,ct,("id",id),("step",f.Step),("variant",f.Variant!));
        foreach(var item in result["models"]!.AsArray().OfType<JsonObject>())
            item["experimentReportId"]=links?[(string)item["model"]!]?.DeepClone();
        if(model!=null && ranked.Length>0 && f.Variant!=Variants[f.Step][0])
        {
            var detail=await One("""
                WITH rows AS (
                 SELECT season,player_group,(m->>'gainSeconds')::double precision AS gain
                 FROM ml.h2_comparison_cells c CROSS JOIN LATERAL jsonb_array_elements(c.metrics->'models') AS m
                 WHERE run_id=@id AND step=@step AND variant=@variant AND band=@band AND side=@side AND m->>'model'=@model
                  AND ((@year=0 AND season>0 AND player_group=@grp) OR (season=@year AND @grp='all' AND player_group<>'all'))
                  AND (m->>'gainSeconds') IS NOT NULL)
                SELECT json_build_object('seasons',count(*) FILTER(WHERE season>0 AND player_group=@grp AND @year=0),
                    'better',count(*) FILTER(WHERE season>0 AND player_group=@grp AND @year=0 AND gain>0),
                    'worst',(SELECT player_group FROM rows WHERE season=@year AND @grp='all' AND gain<0 ORDER BY gain LIMIT 1))::text FROM rows
                """,ct,[..Args(id,f),("model",model)]);
            if(detail!=null && (int)detail["seasons"]!>0)
                narrative+=$" Hata, ölçülen {detail["seasons"]} sezonun {detail["better"]} tanesinde azaldı.";
            var groupName=(string?)detail?["worst"] switch {
                "starter"=>"maça ilk beşte başlayanlarda", "bench_zero"=>"ilk yarıda süre almayan yedeklerde",
                "bench_played"=>"ilk yarıda oynayan yedeklerde", "unknown"=>"rolü bilinmeyenlerde", _=>null };
            if(groupName!=null) narrative+=$" En büyük hata artışı {groupName} görüldü.";
        }
        if (f.Step=="R09" && model!=null && ranked.Length>0)
            narrative+=LongMinutesNarrative(ranked.Single(m=>(string?)m["model"]==model));
        result["narrative"]=narrative;
        return result;
    }

    public async Task<JsonObject> Breakdown(Guid id,ComparisonFilter filter,CancellationToken ct)
    {
        var f=Validate(filter);
        await RequirePublished(id,f.Step,ct);
        return (await One("""
            WITH cells AS (
              SELECT step,variant,season AS year,player_group,band,metrics
              FROM ml.h2_comparison_cells WHERE run_id=@id AND side=@side AND (
              (step=@step AND variant=@variant AND (
                (season>0 AND (@year=0 OR season=@year) AND player_group=@grp AND band=@band) OR
                (season=@year AND player_group<>'all' AND (@grp='all' OR player_group=@grp) AND band<>'all' AND (@band='all' OR band=@band)))) OR
              (season=@year AND player_group=@grp AND band=@band AND variant=CASE WHEN step=@step THEN @variant WHEN step='R04' THEN 'h1' WHEN step='R05' THEN 'transfer' WHEN step='R08' THEN 'combined' WHEN step='R09' THEN 'q4' ELSE 'quarters' END))),
            rows AS (
              SELECT cells.*,v.m || jsonb_build_object('common',metrics->'common','variant',variant) AS m
              FROM cells CROSS JOIN LATERAL jsonb_array_elements(metrics->'models') v(m))
            SELECT json_build_object(
              'seasons',coalesce(jsonb_agg(m || jsonb_build_object('key',year) ORDER BY year) FILTER(WHERE step=@step AND variant=@variant AND year>0 AND player_group=@grp AND band=@band),'[]'),
              'roles',coalesce(jsonb_agg(m || jsonb_build_object('key',player_group,'band',band)) FILTER(WHERE step=@step AND variant=@variant AND year=@year AND player_group<>'all' AND band<>'all'),'[]'),
              'steps',coalesce(jsonb_agg(m || jsonb_build_object('key',step) ORDER BY step) FILTER(WHERE year=@year AND player_group=@grp AND band=@band),'[]')
            )::text FROM rows
            """,ct,Args(id,f)))!;
    }

    public async Task<JsonObject> Players(Guid id,ComparisonFilter filter,int page,int pageSize,string? search,CancellationToken ct,string? underModel=null)
    {
        Page(page,pageSize);
        var f=Validate(filter);
        if (underModel!=null && (f.Step!="R09" || !ModelNames.ContainsKey(underModel))) throw Invalid("Eksik tahmin filtresi için R09 ve geçerli bir model seçin.");
        await RequirePublished(id,f.Step,ct);
        var term=search?.Trim() ?? "";
        if(term.Length>150) throw Invalid("Oyuncu araması en fazla 150 karakter olabilir.");
        return (await One("""
            WITH selected AS (
              SELECT day,game_id,player_id,season,player_name,player_group,margin,h1,actual
              FROM ml.h2_comparison_rows p WHERE run_id=@id AND step=@step AND model=@rowModel AND (@year=0 OR season=@year)
                AND (@onlyMisses=false OR (actual>=1080 AND actual-(predictions->>@variant)::double precision>=180
                    AND (SELECT count(*) FROM ml.h2_comparison_rows a WHERE a.run_id=p.run_id AND a.step=p.step
                         AND a.season=p.season AND a.game_id=p.game_id AND a.player_id=p.player_id
                         AND a.predictions->>'base' IS NOT NULL AND a.predictions->>'margin' IS NOT NULL
                         AND a.predictions->>'role_margin' IS NOT NULL AND a.predictions->>'q4' IS NOT NULL)=4))
                AND (@grp='all' OR player_group=@grp) AND (@term='' OR strpos(lower(player_name),lower(@term))>0 OR player_id::text=@term)
                AND (@side='all' OR @side=CASE WHEN margin IS NULL THEN 'unknown' WHEN margin=0 THEN 'tied' WHEN margin>0 THEN 'leading' ELSE 'trailing' END)
                AND (@band='all' OR @band=CASE WHEN margin IS NULL THEN 'unknown' WHEN margin=0 THEN '0' WHEN abs(margin)<=5 THEN '1-5'
                 WHEN abs(margin)<=10 THEN '6-10' WHEN abs(margin)<=15 THEN '11-15' WHEN abs(margin)<=20 THEN '16-20' ELSE '21+' END)),
            slice AS (SELECT * FROM selected ORDER BY day,game_id,player_id LIMIT @size OFFSET @skip),
            part AS (
              SELECT s.day,s.game_id AS "gameId",s.player_id AS "playerId",s.season,s.player_name AS "playerName",s.player_group AS "group",
                s.margin,s.h1 AS "h1Seconds",s.actual AS "actualSeconds",
                (SELECT jsonb_object_agg(p.model,p.predictions->@variant) FROM ml.h2_comparison_rows p
                 WHERE p.run_id=@id AND p.step=@step AND p.season=s.season AND p.game_id=s.game_id AND p.player_id=s.player_id) AS predictions
              FROM slice s)
            SELECT json_build_object('total',(SELECT count(*) FROM selected),'items',coalesce(json_agg(part ORDER BY day,"gameId","playerId"),'[]'),'page',@page,'pageSize',@size)::text FROM part
            """,ct,[..Args(id,f),("page",page),("size",pageSize),("skip",(page-1)*pageSize),("term",term),
                ("onlyMisses",underModel!=null),("rowModel",underModel ?? "ridge")]))!;
    }

    public async Task<JsonObject?> Report(Guid id,CancellationToken ct)
    {
        var report=await One($"""
            SELECT json_build_object('id',p.id,'runId',p.run_id,'step',p.step,'model',p.model,'variant',p.variant,
                'title',p.title,'status',r.status,'createdAt',p.created_at,'sourceRunId',r.source_run_id,
                'scope',{RunScope},'settings',r.settings,'reportType',CASE WHEN p.model IS NULL THEN 'h2_model_comparison' ELSE 'h2_model_experiment' END)::text
            FROM ml.h2_comparison_reports p JOIN ml.h2_comparison_runs r ON r.id=p.run_id WHERE p.id=@id AND r.status='completed'
            """,ct,("id",id));
        if (report==null) return null;
        var r09=(string?)report["scope"]=="R09";
        var runId=(Guid)report["runId"]!;
        var mainStep=r09 ? "R09" : "R08";
        var result=await Summary(runId,new((string?)report["step"] ?? mainStep,(string?)report["variant"]),ct,(string?)report["model"]);
        if(report["model"]==null)
        {
            var studies=new JsonArray();
            foreach(var step in r09 ? new[]{"R09"} : LegacySteps)
                studies.Add(step==mainStep ? result.DeepClone() : await Summary(runId,new(step,Primary(step)),ct));
            report["studyResults"]=studies;
            if (r09)
            {
                var variants=new JsonArray();
                foreach (var variant in Variants["R09"])
                    variants.Add(variant==Primary("R09") ? result.DeepClone() : await Summary(runId,new("R09",variant),ct));
                report["variantResults"]=variants;
            }
        }
        report["metrics"]=result;
        report["narrative"]=(string?)result["narrative"];
        return report;
    }
}

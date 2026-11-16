using System.Text.Json.Nodes;
using Npgsql;
using NbaBetMotor.Application.Models;

namespace NbaBetMotor.Infrastructure.H2Comparison;

public sealed record ComparisonRequest(string IdempotencyKey, JsonObject? Parameters, string? Scope = null);
public sealed record ComparisonFilter(string Step = "R04", string? Variant = null, int? Season = null,
    string Group = "all", string Band = "all", string Side = "all");

public sealed partial class ComparisonStore(NpgsqlDataSource source)
{
    private const string LegacyScope = "R04-R08";
    private const string RunScope = "coalesce(r.requested_settings->>'scope','R04-R08')";
    private static readonly string[] LegacySteps = ["R04","R05","R06","R07","R08"];
    internal static readonly Dictionary<string,string[]> Variants = new()
    {
        ["R04"]=["history","h1"], ["R05"]=["base","trend","context","transfer"],
        ["R06"]=["base","deviation","quarters"], ["R07"]=["base","linear","categories","quarters"],
        ["R08"]=["base","raw","deviation","combined","shooting","handling","rebounds","defense"],
        ["R09"]=["base","margin","role_margin","q4"]
    };
    internal static string Primary(string step) => step == "R08" ? "combined" : Variants[step][^1];
    private static H2MinutesStudyValidationException Invalid(string message) => new(message);
    private static void Page(int page, int size)
    {
        if (page is < 1 or > 100000 || size is < 1 or > 100) throw Invalid("Geçerli sayfa ve 1–100 satır seçin.");
    }
    private static readonly Dictionary<string,Dictionary<string,(double Min,double Max,bool Integral)>> Limits = new()
    {
        ["ridge"] = new() { ["alpha"]=(double.Epsilon,1e6,false) },
        ["random_forest"] = new() { ["n_estimators"]=(1,256,true),["max_depth"]=(1,24,true),["min_samples_leaf"]=(1,256,true) },
        ["catboost"] = new() { ["iterations"]=(1,512,true),["depth"]=(1,10,true),["learning_rate"]=(double.Epsilon,1,false) },
        ["ebm"] = new() { ["max_rounds"]=(1,1024,true),["max_bins"]=(4,256,true),["interactions"]=(0,10,true),["learning_rate"]=(double.Epsilon,1,false) }
    };
    private static JsonObject ValidateSettings(JsonObject? input)
    {
        var validated=new JsonObject();
        foreach (var (model,values) in input ?? [])
        {
            if (!Limits.TryGetValue(model,out var limits) || values is not JsonObject options)
                throw Invalid("Model ayarları geçersiz.");
            var normalized=new JsonObject();
            foreach (var (key,value) in options)
            {
                if (!limits.TryGetValue(key,out var range) || value is not JsonValue number ||
                    !number.TryGetValue<double>(out var v) || !double.IsFinite(v) || v<range.Min || v>range.Max ||
                    (range.Integral && Math.Truncate(v)!=v)) throw Invalid($"{model} / {key} değeri geçersiz.");
                normalized[key]=range.Integral ? JsonValue.Create((int)v) : JsonValue.Create(v);
            }
            validated[model]=normalized;
        }
        return new JsonObject { ["parameters"] = validated };
    }

    private async Task<JsonObject?> One(string sql,CancellationToken ct,params (string,object)[] args)
    {
        await using var cmd = source.CreateCommand(sql);
        foreach (var (name,value) in args) cmd.Parameters.AddWithValue(name,value);
        var result = await cmd.ExecuteScalarAsync(ct);
        return result is string json ? JsonNode.Parse(json)!.AsObject() : null;
    }

    private const string JobColumns = $"""
        r.id, r.title,r.status,r.created_at AS "createdAt",r.completed_at AS "completedAt",r.error,r.settings,
        {RunScope} AS scope,coalesce(r.requested_settings->'stepKeys','["R04","R05","R06","R07","R08"]'::jsonb) AS "stepKeys",
        r.source_run_id AS "sourceRunId",
        (SELECT count(*) FROM ml.h2_comparison_days d WHERE d.run_id=r.id) AS "daysCompleted"
        """;
    public async Task<JsonObject> Get(Guid id,CancellationToken ct) =>
        await One($"""
            SELECT row_to_json(j)::text FROM (
                SELECT {JobColumns},(SELECT count(DISTINCT (season_end_year,game_date)) FROM ml.h2_performance_games
                    WHERE run_id=r.source_run_id) * CASE WHEN {RunScope}='R09' THEN 4 ELSE 20 END AS "totalDays",
                    (SELECT coalesce(json_agg(p ORDER BY season,step,model),'[]') FROM (
                        SELECT step,model,season,count(*) AS days,sum(training_ms) AS "trainingMs",max(day) AS "lastDay"
                        FROM ml.h2_comparison_days WHERE run_id=r.id GROUP BY step,model,season) p) AS progress
                FROM ml.h2_comparison_runs r WHERE r.id=@id
            ) j
            """,ct,("id",id))
        ?? throw new KeyNotFoundException();

    private static void ValidateScope(string? scope)
    {
        if (scope is not (null or LegacyScope or "R09")) throw Invalid("Karşılaştırma kapsamı R04-R08 veya R09 olmalıdır.");
    }

    public async Task<JsonObject> List(int page,int pageSize,CancellationToken ct,string? scope=null)
    {
        Page(page,pageSize);
        ValidateScope(scope);
        return (await One($"""
            SELECT json_build_object('items',coalesce(json_agg(j),'[]'),'scope',nullif(@scope,''),'total',(SELECT count(*) FROM ml.h2_comparison_runs r WHERE (@scope='' OR {RunScope}=@scope)),
                'page',@page,'pageSize',@size)::text FROM (SELECT {JobColumns} FROM ml.h2_comparison_runs r
                WHERE (@scope='' OR {RunScope}=@scope)
                ORDER BY r.created_at DESC,r.id LIMIT @size OFFSET @skip) j
            """,ct,("size",pageSize),("page",page),("skip",(page-1)*pageSize),("scope",scope ?? "")))!;
    }

    public async Task<JsonObject> Start(ComparisonRequest req,CancellationToken ct)
    {
        var key=req.IdempotencyKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length>160 || key.Contains('\0')) throw Invalid("İstek kimliği 1–160 karakter olmalıdır.");
        ValidateScope(req.Scope);
        var settings=ValidateSettings(req.Parameters);
        if (req.Scope=="R09")
        {
            settings["scope"]="R09";
            settings["stepKeys"]=new JsonArray("R09");
        }
        var title=req.Scope=="R09" ? "R09 · Devre farkı, rol ve geçmiş Q4" : "R04–R08 · Dört model";
        var row=await One("""
            WITH added AS (
                INSERT INTO ml.h2_comparison_runs(id,idempotency_key,title,status,source_run_id,settings,requested_settings)
                SELECT gen_random_uuid(),@key,@title || ' · ' || to_char(now() at time zone 'UTC','YYYY-MM-DD HH24:MI') || ' UTC',
                    'queued',id,'{}'::jsonb,@settings::jsonb FROM ml.h2_performance_runs WHERE status='completed' AND card_window='all'
                ORDER BY completed_at DESC,id LIMIT 1
                ON CONFLICT(idempotency_key) DO UPDATE SET idempotency_key=excluded.idempotency_key
                RETURNING id,requested_settings)
            SELECT json_build_object('id',id,'matches',requested_settings=@settings::jsonb)::text FROM added
            """,ct,("key",key),("title",title),("settings",settings.ToJsonString())) ?? throw new H2MinutesStudyConflictException("Dört kart pencereli yayımlanmış R08 raporu gereklidir.");
        if (!(bool)row["matches"]!) throw new H2MinutesStudyConflictException("Aynı istek kimliği farklı ayarlarla kullanıldı.");
        return await Get((Guid)row["id"]!,ct);
    }

    public async Task<JsonObject> Resume(Guid id,CancellationToken ct)
    {
        await using var cmd=source.CreateCommand("UPDATE ml.h2_comparison_runs SET status='queued',error=NULL,completed_at=NULL WHERE id=@id AND status='failed'");
        cmd.Parameters.AddWithValue("id",id);
        if (await cmd.ExecuteNonQueryAsync(ct)==0) {
            _=await Get(id,ct);
            throw new H2MinutesStudyConflictException("Yalnız başarısız bir çalışma yeniden başlatılabilir.");
        }
        return await Get(id,ct);
    }

    private static ComparisonFilter Validate(ComparisonFilter f)
    {
        if (!Variants.TryGetValue(f.Step,out var variants) || (f.Variant!=null && !variants.Contains(f.Variant)) ||
            (f.Season.HasValue && f.Season is not (0 or 2023 or 2024 or 2025 or 2026)) ||
            f.Group is not ("all" or "starter" or "bench_played" or "bench_zero" or "unknown") ||
            f.Side is not ("all" or "leading" or "trailing" or "tied" or "unknown") ||
            f.Band is not ("all" or "0" or "1-5" or "6-10" or "11-15" or "16-20" or "21+" or "unknown"))
            throw Invalid("Araştırma, sürüm veya seçilen filtre geçersiz.");
        return f with {Variant=f.Variant ?? Primary(f.Step),Season=f.Season ?? 0};
    }

    private static (string,object)[] Args(Guid id, ComparisonFilter f) =>
        [("id",id),("step",f.Step),("variant",f.Variant!),("year",f.Season!.Value),("grp",f.Group),("band",f.Band),("side",f.Side)];

    private async Task RequirePublished(Guid id,string step,CancellationToken ct)
    {
        await using var cmd=source.CreateCommand($"SELECT status,{RunScope} FROM ml.h2_comparison_runs r WHERE id=@id");
        cmd.Parameters.AddWithValue("id",id);
        await using var reader=await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) throw new KeyNotFoundException();
        if ((reader.GetString(1)=="R09") != (step=="R09")) throw Invalid("Seçilen araştırma bu koşunun kapsamında bulunmuyor.");
        if (reader.GetString(0)!="completed") throw new H2MinutesStudyConflictException("Karşılaştırma tamamlanınca sonuçlar yayımlanır.");
    }
}

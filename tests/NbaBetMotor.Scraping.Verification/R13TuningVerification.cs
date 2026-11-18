using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyTuningArchive(HttpClient client, string connection)
    {
        const string index = "/api/models/h2-minutes/tunings";
        var id = Guid.NewGuid();
        Check((int)(await Get<JsonObject>(client, index))["total"]! == 0, "Unseeded R13 report exists.");
        Check((await Get<JsonObject>(client, index + "/progress"))["run"] == null, "Unseeded R13 progress exists.");
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        async Task Seed(string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, db);
            cmd.Parameters.AddWithValue("id", id);
            await cmd.ExecuteNonQueryAsync();
        }
        await Seed("""
            INSERT INTO ml.h2_tuning_runs(id,source_ablation_id,source_allocation_id,settings,status,completed_units,total_units,unit_label)
            SELECT @id,id,source_allocation_id,'{}','running',1,4,'gün' FROM ml.h2_ablation_runs LIMIT 1;
            INSERT INTO ml.h2_tuning_reports(id,run_id,kind,title,document)
            VALUES(@id,@id,'comparison','R13 fixture','{"summary":"Geçmişe dayalı ayar seçimi"}');
            INSERT INTO ml.h2_tuning_slices VALUES(@id,2025,'starter','{"common":9}');
            INSERT INTO ml.h2_tuning_selections VALUES
              (@id,'2024-12-25','ridge/core','{"season":2025,"preset":"default","priorDays":2,"lastObservedDay":"2024-12-24"}'),
              (@id,'2024-12-26','ridge/core','{"season":2025,"preset":"balanced","priorDays":3,"lastObservedDay":"2024-12-25"}'),
              (@id,'2025-12-25','ridge/core','{"season":2026,"preset":"default","priorDays":0,"lastObservedDay":null}');
            """);
        var path = $"{index}/{id}";
        var progress = (await Get<JsonObject>(client, index + "/progress"))["run"]!;
        Check((Guid)progress["id"]! == id && (int)progress["completedUnits"]! == 1, "R13 progress denominator lost.");
        Check((int)(await Get<JsonObject>(client, index))["total"]! == 0, "Unfinished R13 report leaked.");
        await Error(client, HttpMethod.Get, $"/api/reports/{id}", HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Get, path + "/slice", HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Get, path + "/selections", HttpStatusCode.NotFound);
        await Seed("UPDATE ml.h2_tuning_runs SET completed_units=total_units,status='completed' WHERE id=@id");
        var list = await Get<JsonObject>(client, index);
        Check((int)list["total"]! == 1 && (Guid)list["items"]![0]!["id"]! == id &&
            list["items"]![0]!["document"] == null, "R13 title list loaded result body.");
        Check((string?)(await Get<JsonObject>(client, $"/api/reports/{id}"))["reportType"] == "h2_minutes_tuning",
            "R13 report handler mismatch.");
        var reports = await Get<JsonObject>(client, "/api/reports?pageSize=100");
        Check(reports["items"]!.AsArray().Any(r => (Guid)r!["id"]! == id), "Reports is missing R13.");
        Check((int)(await Get<JsonObject>(client, path + "/slice?season=2025&group=starter"))["metrics"]!["common"]! == 9,
            "R13 slice scope changed.");
        Check((await Get<JsonObject>(client, path + "/slice"))["metrics"] == null, "Missing R13 metrics presented as zero.");
        var choices = await Get<JsonObject>(client, path + "/selections?key=ridge%2Fcore&season=2025&pageSize=1");
        Check((int)choices["total"]! == 2 && choices["items"]!.AsArray().Count == 1 &&
            (string?)choices["items"]![0]!["day"] == "2024-12-26" &&
            (string?)choices["items"]![0]!["preset"] == "balanced", "R13 selections paging or dates failed.");
        var next = await Get<JsonObject>(client, path + "/selections?key=ridge%2Fcore&season=2025&page=2&pageSize=1");
        Check((string?)next["items"]![0]!["lastObservedDay"] == "2024-12-24", "R13 historical cutoff replaced.");
        Check((int)(await Get<JsonObject>(client, path + "/selections?key=global"))["total"]! == 0,
            "Empty R13 selection replaced by unrelated selector.");
        await Error(client, HttpMethod.Get, index + "?page=0", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/slice?season=2027", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/slice?group=wrong", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/selections?season=2027", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/selections?key=wrong", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/selections?pageSize=101", HttpStatusCode.BadRequest);
    }
}

using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyAblationArchive(HttpClient client, string connection)
    {
        const string index = "/api/models/h2-minutes/ablations";
        var id = Guid.NewGuid();
        var path = $"{index}/{id}/slice";
        Check((int)(await Get<JsonObject>(client, index))["total"]! == 0, "Unseeded R12 archive contains a report.");
        Check((await Get<JsonObject>(client, index + "/progress"))["run"] == null, "Unseeded R12 run exists.");
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        async Task Seed(string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, db);
            cmd.Parameters.AddWithValue("id", id);
            await cmd.ExecuteNonQueryAsync();
        }
        await Seed("""
            INSERT INTO ml.h2_ablation_runs(id,source_allocation_id,settings,status,completed_units,total_units,unit_label)
            SELECT @id,id,'{}','running',1,4,'gün' FROM ml.h2_allocation_reports LIMIT 1;
            INSERT INTO ml.h2_ablation_reports(id,source_allocation_id,title,document)
            SELECT id,source_allocation_id,'R12 fixture','{"summary":"Sekiz grup"}'
            FROM ml.h2_ablation_runs WHERE id=@id;
            INSERT INTO ml.h2_ablation_slices VALUES(@id,2025,'starter','{"common":9}');
            """);
        var progress = (await Get<JsonObject>(client, index + "/progress"))["run"]!;
        Check((Guid)progress["id"]! == id && (int)progress["completedUnits"]! == 1 && (int)progress["totalUnits"]! == 4,
            "Incomplete R12 progress lost its denominator.");
        await Error(client, HttpMethod.Get, path, HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Get, $"/api/reports/{id}", HttpStatusCode.NotFound);
        Check((int)(await Get<JsonObject>(client, index))["total"]! == 0, "Incomplete R12 report leaked.");
        await Seed("UPDATE ml.h2_ablation_runs SET completed_units=total_units,status='completed' WHERE id=@id");
        var list = await Get<JsonObject>(client, index);
        Check((int)list["total"]! == 1 && (Guid)list["items"]![0]!["id"]! == id &&
              list["items"]![0]!["document"] == null, "R12 list must only load the published title.");
        var generalList = await Get<JsonObject>(client, "/api/reports?pageSize=100");
        Check(generalList["items"]!.AsArray().Any(r => (Guid)r!["id"]! == id), "Reports is missing published R12.");
        var detail = await Get<JsonObject>(client, $"/api/reports/{id}");
        Check((string?)detail["reportType"] == "h2_minutes_ablation" && (string?)detail["summary"] == "Sekiz grup",
            "R12 report document mismatch.");
        var filtered = await Get<JsonObject>(client, path + "?season=2025&group=starter");
        Check((int)filtered["metrics"]!["common"]! == 9 && (string?)filtered["group"] == "starter",
            "R12 slice scope mismatch.");
        Check((await Get<JsonObject>(client, path))["metrics"] == null, "Missing R12 metrics reported as zero.");
        await Error(client, HttpMethod.Get, index + "?page=0", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "?season=2027", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "?group=invalid", HttpStatusCode.BadRequest);
    }
}

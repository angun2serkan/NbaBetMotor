using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyAllocationArchive(HttpClient client, string connection)
    {
        const string index = "/api/models/h2-minutes/allocations";
        var empty = await Get<JsonObject>(client, index);
        Check((int)empty["total"]! == 0, "Empty allocation archive manufactured an experiment.");
        var id = Guid.NewGuid();
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        async Task Seed(string sql)
        {
            await using var cmd = new NpgsqlCommand(sql, db);
            cmd.Parameters.AddWithValue("id", id);
            await cmd.ExecuteNonQueryAsync();
        }
        await Seed("""
            INSERT INTO ml.h2_allocation_reports(id,source_run_id,title)
            SELECT @id,id,'R11 fixture' FROM ml.h2_comparison_runs ORDER BY created_at,id LIMIT 1;
            INSERT INTO ml.h2_allocation_rows
            (report_id,season,day,game_id,team_id,team_name,player_id,player_name,player_group,h1,actual,
             history_games,b0_source,b1_source,b2_source,raw,allocated,is_common,reference_team,team_status)
            VALUES
             (@id,2025,'2025-01-05',7,100,'Takım 1',55,'A, "Oyuncu"','starter',980,NULL,7,'H1','past','blend',
               '{"b0":980,"b1":800,"b2":935,"ridge":900}', '{"b0":980,"b1":850,"b2":944,"ridge":909}',true,true,'available'),
             (@id,2025,'2025-01-05',7,99,'Takım 2',66,'B Oyuncu','bench_zero',0,NULL,0,'H1','fallback','fallback',
               '{"b0":0,"b1":0,"b2":0}', '{"b0":0,"b1":0,"b2":0}',false,true,'reference_only');
            """);
        var path = $"{index}/{id}";
        Check((int)(await Get<JsonObject>(client, index))["total"]! == 0, "Staged forecasts became visible.");
        await Error(client, HttpMethod.Get, $"/api/reports/{id}", HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Get, path + "/players", HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Get, path + "/players.csv", HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Get, path + "/slice", HttpStatusCode.NotFound);
        await Seed("""
            UPDATE ml.h2_allocation_rows SET actual=CASE player_id WHEN 55 THEN 1044 ELSE 0 END WHERE report_id=@id;
            INSERT INTO ml.h2_allocation_slices VALUES(@id,2025,'starter','{"common":1,"methods":[{"id":"b2"}]}');
            UPDATE ml.h2_allocation_reports SET document='{"summary":"Arşiv deneyi","settings":{"alpha":0.75}}' WHERE id=@id;
            """);
        var list = await Get<JsonObject>(client, index);
        Check((int)list["total"]! == 1 && (Guid)list["items"]![0]!["id"]! == id &&
              list["items"]![0]!["document"] == null, "Index failed to list an immutable allocation title.");
        var archive = await Get<JsonObject>(client, "/api/reports?pageSize=100");
        Check(archive["items"]!.AsArray().Any(r => (Guid)r!["id"]! == id), "R11 report missing from Reports.");
        var detail = await Get<JsonObject>(client, $"/api/reports/{id}");
        Check((string?)detail["reportType"] == "h2_minutes_allocation" && (decimal)detail["settings"]!["alpha"]! == .75m,
            "Allocation provenance/settings not returned.");
        var measured = await Get<JsonObject>(client, path + "/slice?season=2025&group=starter");
        Check((int)measured["metrics"]!["common"]! == 1, "R11 subgroup was replaced.");
        Check((await Get<JsonObject>(client, path + "/slice?season=2023"))["metrics"] == null,
            "Missing R11 metrics interpreted as zero.");
        var page = await Get<JsonObject>(client, path + "/players?page=2&pageSize=1");
        var row = page["items"]![0]!;
        Check((int)page["total"]! == 2 && (long)row["playerId"]! == 55 && (int)row["actualSeconds"]! == 1044 &&
              (int)row["forecast"]!["raw"]!["b2"]! == 935 && (int)row["forecast"]!["allocated"]!["b2"]! == 944 &&
              (string?)row["forecast"]!["sources"]!["b1"] == "past", "Allocation pagination/raw/adjusted forecasts or source lost.");
        var found = await Get<JsonObject>(client, path + "/players?season=2025&gameId=7&teamId=99&group=bench_zero&search=66");
        Check((int)found["total"]! == 1 && (int)found["items"]![0]!["actualSeconds"]! == 0,
            "R11 exact player search, zero-minute or filters failed.");
        Check((int)(await Get<JsonObject>(client, path + "/players?search=%25"))["total"]! == 0,
            "R11 search treated literal wildcard as a pattern.");
        Check((int)(await Get<JsonObject>(client, path + "/players?search=oyUncu&page=9"))["total"]! == 2,
            "Empty page lost filtered total.");
        using var response = await client.GetAsync(path + "/players.csv?teamId=100");
        var csv = await response.Content.ReadAsStringAsync();
        Check(response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType == "text/csv" &&
              csv.Contains("b2RawSeconds,b2AllocatedSeconds") && csv.Contains("\"A, \"\"Oyuncu\"\"\"") &&
              csv.Contains("2025-01-05") && !csv.Contains("Takım 2"), "CSV export failed to preserve filter, seconds, or string escaping.");
        await Error(client, HttpMethod.Get, index + "?pageSize=150", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/slice?season=2027", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/players?group=unregistered", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/players?gameId=-1", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, path + "/players.csv?search="+new string('a',101), HttpStatusCode.BadRequest);
    }
}

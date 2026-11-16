using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyResearchPublication(HttpClient client, string connection)
    {
        const string path = "/api/models/h2-minutes/research";
        var empty = await Get<JsonObject>(client, path);
        Check((int)empty["total"]! == 0 && empty["publicationId"] == null, "Empty research index manufactured a result.");
        await Error(client, HttpMethod.Get, path + "?pageSize=0", HttpStatusCode.BadRequest);
        var publication = Guid.NewGuid();
        var ids = new Dictionary<int, Guid>();
        await using var db = new NpgsqlConnection(connection);
        await db.OpenAsync();
        for (int n = 1; n <= 6; n++)
        {
            await using var report = new NpgsqlCommand("""
                INSERT INTO ml.h2_research_reports(id,publication_id,question_id,step,source_run_id,title,document)
                SELECT gen_random_uuid(),@publication,@question,@step,id,@title,
                    '{"summary":"İzole ölçüm","candidates":[{"feature":"Fixture özelliği"}]}'::jsonb
                FROM ml.h2_comparison_runs ORDER BY created_at,id LIMIT 1 RETURNING id
                """, db);
            report.Parameters.AddWithValue("publication", publication);
            report.Parameters.AddWithValue("question", $"H{n:00}");
            report.Parameters.AddWithValue("step", $"R{n+3:00}");
            report.Parameters.AddWithValue("title", $"R10 fixture H{n:00}");
            ids[n] = (Guid)(await report.ExecuteScalarAsync())!;
            if (n == 5)
            {
                Check((int)(await Get<JsonObject>(client, path))["total"]! == 0, "Incomplete edition visible in research index.");
                await Error(client, HttpMethod.Get, $"/api/reports/{ids[1]}", HttpStatusCode.NotFound);
            }
        }
        var page = await Get<JsonObject>(client, path + "?page=2&pageSize=2");
        Check((Guid)page["publicationId"]! == publication && (int)page["total"]! == 6 &&
            (Guid)page["items"]![0]!["id"]! == ids[3] && page["candidates"]!.AsArray().Count == 6 &&
            (Guid)page["candidates"]![5]!["reportId"]! == ids[6], "Research index lost edition, pagination or candidate provenance.");
        var archive = await Get<JsonObject>(client, "/api/reports?pageSize=100");
        Check(ids.Values.All(id => archive["items"]!.AsArray().Any(r => (Guid)r!["id"]! == id)),
            "Research titles missing from Reports.");
        var detail = await Get<JsonObject>(client, $"/api/reports/{ids[3]}");
        Check((Guid)detail["id"]! == ids[3] && (string?)detail["questionId"] == "H03" &&
            (string?)detail["reportType"] == "h2_research_synthesis" && (string?)detail["summary"] == "İzole ölçüm",
            "Wrong R10 archive metadata.");
        await using (var slice = new NpgsqlCommand("""
            INSERT INTO ml.h2_research_slices VALUES(@id,'ebm',2025,'bench_played','{"common":12,"biasSeconds":-10.2}')
            """, db))
        {
            slice.Parameters.AddWithValue("id", ids[3]);
            await slice.ExecuteNonQueryAsync();
        }
        var filtered = await Get<JsonObject>(client, $"{path}/{ids[3]}/slice?model=ebm&season=2025&group=bench_played");
        Check((int)filtered["metrics"]!["common"]! == 12 && (double)filtered["metrics"]!["biasSeconds"]! == -10.2,
            "The R10 slice did not preserve the archived player group, model and season.");
        Check((await Get<JsonObject>(client, $"{path}/{ids[3]}/slice"))["metrics"] == null,
            "Absent research slice was silently replaced by an unrelated measurement.");
        await Error(client, HttpMethod.Get, $"{path}/{ids[3]}/slice?season=2027", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, $"{path}/{ids[3]}/slice?model=invalid", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, $"{path}/{ids[3]}/slice?group=invalid", HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, $"{path}/{Guid.NewGuid()}/slice", HttpStatusCode.NotFound);
    }
}

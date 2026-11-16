using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Npgsql;

internal static partial class H2MinutesStudiesVerification
{
    private static async Task VerifyComparisonRequests(HttpClient client,string connection)
    {
        const string path="/api/models/h2-minutes/comparisons";
        var body=new {idempotencyKey="four-model-fixture",parameters=new {catboost=new {iterations=15.0}}};
        async Task<Guid> Start()
        {
            using var response=await client.PostAsJsonAsync(path,body);
            Check(response.StatusCode==HttpStatusCode.Accepted,"Comparison launch failed: "+await response.Content.ReadAsStringAsync());
            return (Guid)(await response.Content.ReadFromJsonAsync<JsonObject>())!["id"]!;
        }
        var attempts=await Task.WhenAll(Start(),Start());
        Check(attempts[0]==attempts[1],"Concurrent comparison launch duplicated a run.");
        var id=attempts[0];
        var job=await Get<JsonObject>(client,$"{path}/{id}");
        Check((string?)job["status"]=="queued" && (int)job["daysCompleted"]! == 0,"Fresh job status or progress is invalid.");
        await Error(client,HttpMethod.Post,path,HttpStatusCode.Conflict,new {body.idempotencyKey, parameters=new {ridge=new {alpha=2}}});
        await Error(client,HttpMethod.Post,path,HttpStatusCode.BadRequest,new {idempotencyKey="invalid",parameters=new {ebm=new {interactions=-1}}});
        await Error(client,HttpMethod.Get,$"{path}/{id}/summary?step=R99",HttpStatusCode.BadRequest);
        await Error(client,HttpMethod.Get,$"{path}/{id}/summary?step=R08",HttpStatusCode.Conflict);
        var r09Body=new { idempotencyKey="r09-fixture", scope="R09", parameters=new { } };
        using var created=await client.PostAsJsonAsync(path,r09Body);
        Check(created.StatusCode==HttpStatusCode.Accepted,"R09 launch failed.");
        var r09=(await created.Content.ReadFromJsonAsync<JsonObject>())!;
        var r09Id=(Guid)r09["id"]!;
        Check((string?)r09["scope"]=="R09" && (string?)r09["stepKeys"]![0]=="R09" &&
              (int)r09["totalDays"]!*5==(int)job["totalDays"]!, "R09 study scope or daily model count is incorrect.");
        using var repeated=await client.PostAsJsonAsync(path,r09Body);
        Check(repeated.StatusCode==HttpStatusCode.Accepted && (Guid)(await repeated.Content.ReadFromJsonAsync<JsonObject>())!["id"]! == r09Id,
            "R09 repeated launch changed run ID.");
        var r09List=await Get<JsonObject>(client,$"{path}?scope=R09");
        Check((string?)r09List["scope"]=="R09" && (int)r09List["total"]! == 1 && (Guid)r09List["items"]![0]!["id"]! == r09Id,
            "R09 archive scope or filtering failed.");
        await Error(client,HttpMethod.Post,path,HttpStatusCode.Conflict,new {idempotencyKey="r09-fixture"});
        await Error(client,HttpMethod.Post,path,HttpStatusCode.BadRequest,new {idempotencyKey="other-fixture",scope="R10"});
        await Error(client,HttpMethod.Get,$"{path}/{id}/summary?step=R09",HttpStatusCode.BadRequest);
        await Error(client,HttpMethod.Get,$"{path}/{r09Id}/summary?step=R09",HttpStatusCode.Conflict);
        await Error(client,HttpMethod.Get,$"{path}/{r09Id}/players?step=R09&underModel=other",HttpStatusCode.BadRequest);
        await using var conn=new NpgsqlConnection(connection);
        await conn.OpenAsync();
        await using var mark=new NpgsqlCommand("UPDATE ml.h2_comparison_runs SET status='failed' WHERE id=@id RETURNING settings,requested_settings",conn);
        mark.Parameters.AddWithValue("id",id);
        await using(var reader=await mark.ExecuteReaderAsync())
        {
            Check(await reader.ReadAsync() && JsonNode.Parse(reader.GetString(0))!.AsObject().Count==0 &&
              (int)JsonNode.Parse(reader.GetString(1))!["parameters"]!["catboost"]!["iterations"]! ==15,
              "Requested parameters must be distinct from the trained manifest.");
        }
        using var resume=await client.PostAsync($"{path}/{id}/resume",null);
        Check(resume.StatusCode==HttpStatusCode.Accepted && (string?)(await resume.Content.ReadFromJsonAsync<JsonObject>())!["status"]=="queued",
            "Failed run could not resume.");
    }
}

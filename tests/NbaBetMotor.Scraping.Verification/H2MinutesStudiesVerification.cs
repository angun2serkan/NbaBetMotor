using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application.Models;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static partial class H2MinutesStudiesVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private const string Definitions = "/api/models/h2-minutes/test-definitions";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static int _checks;

    public static void RunProtocol()
    {
        var before = _checks;
        Check(H2MinutesStudyProtocol.Models.Select(x => x.Id).SequenceEqual(new[] { "ridge", "random_forest", "catboost", "ebm" }), "Approved learner list changed.");
        Check(H2MinutesStudyProtocol.CardWindows.Select(x => x.Value).Order().SequenceEqual(new[] { 0, 5, 10, 20 }), "Card windows changed.");
        Check(H2MinutesStudyProtocol.IsScoredGame(2023, new(2023, 1, 1)), "January start was excluded.");
        Check(!H2MinutesStudyProtocol.IsScoredGame(2023, new(2022, 12, 31)), "Warmup was scored.");
        foreach (var year in new[] { 2023, 2024, 2025, 2026 })
            Check(H2MinutesStudyProtocol.IsScoredGame(year, new(year, 1, 2)), "One approved season was locked.");
        Check(!H2MinutesStudyProtocol.IsScoredGame(2027, new(2026, 11, 1)), "An unapproved season was scored.");
        Check(!H2MinutesStudyProtocol.IsScoredGame(2024, new(2024, 1, 1), true), "Review game was scored.");
        Check(H2MinutesStudyProtocol.CanUseTrainingGame(2023, new(2023, 1, 1), 2023, new(2022, 10, 20)), "Warmup training was excluded.");
        Check(H2MinutesStudyProtocol.CanUseTrainingGame(2024, new(2024, 1, 10), 2024, new(2024, 1, 9)), "Prior game day was excluded.");
        Check(!H2MinutesStudyProtocol.CanUseTrainingGame(2024, new(2024, 1, 10), 2024, new(2024, 1, 10)), "Same-day result leaked.");
        Check(!H2MinutesStudyProtocol.CanUseTrainingGame(2024, new(2024, 1, 10), 2024, new(2024, 1, 11)), "Future result leaked.");
        Check(!H2MinutesStudyProtocol.CanUseTrainingGame(2024, new(2024, 1, 10), 2023, new(2023, 1, 9)), "Prior-season training leaked.");
        Check(!H2MinutesStudyProtocol.CanUseTrainingGame(2024, new(2024, 1, 10), 2024, new(2024, 1, 9), true), "Review game entered training.");
        Check(H2MinutesStudyProtocol.Current.PreviousSeasonAnnualCardAllowed && H2MinutesStudyProtocol.Current.RefitFrequency == "daily_after_game_day"
            && H2MinutesStudyProtocol.Current.SourceGameDay == "source_game_date", "Training cadence, card reference or source game-day identity changed.");
        Console.WriteLine($"H2 study protocol verification passed: {_checks - before} chronology and scope checks.");
    }

    public static async Task RunAsync(string connectionString, bool httpFixture = false)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("H2 studies require an isolated workflow test database.");
        _checks = 0; RunProtocol();
        var database = Prefix + "h2studies_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var command = new NpgsqlCommand($"CREATE DATABASE {database} TEMPLATE template0", admin)) await command.ExecuteNonQueryAsync();
        settings.Database = database;
        var isolated = settings.ConnectionString;
        try
        {
            await using (var db = Context(isolated))
            {
                await db.Database.MigrateAsync();
                await db.Database.MigrateAsync();
                Check(!db.Database.HasPendingModelChanges(), "Migration does not match the runtime model.");
            }
            await using var app = App(isolated);
            await app.StartAsync();
            try
            {
                var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
                using var client = new HttpClient { BaseAddress = new(address), Timeout = TimeSpan.FromSeconds(20) };
                if (httpFixture)
                {
                    var report = await SeedReport(app.Services, isolated);
                    var stopFile = Path.Combine(Path.GetTempPath(), "h2-studies-stop-" + Guid.NewGuid().ToString("N"));
                    var metadata = new { address, reportId = report.Id, definitionId = report.TestDefinition.Id, stopFile, database };
                    await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "h2-studies-http-fixture.json"), JsonSerializer.Serialize(metadata, Json));
                    Console.WriteLine("H2_STUDIES_HTTP_FIXTURE " + JsonSerializer.Serialize(metadata, Json));
                    var until = DateTimeOffset.UtcNow.AddMinutes(30);
                    while (!File.Exists(stopFile) && DateTimeOffset.UtcNow < until) await Task.Delay(500);
                    if (File.Exists(stopFile)) File.Delete(stopFile);
                    return;
                }
                await VerifyHttp(client, app.Services, isolated);
            }
            finally { await app.StopAsync(); }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var drop = new NpgsqlCommand($"DROP DATABASE {database} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"H2 study verification passed: {_checks} isolated HTTP, persistence, idempotency, chronology and genuine report checks.");
    }

    private static async Task VerifyHttp(HttpClient client, IServiceProvider services, string connection)
    {
        var options = await Get<H2MinutesStudyOptions>(client, "/api/models/h2-minutes/options");
        Check(!options.ExecutionAvailable && options.Protocol.SeasonEndYears.Count == 4, "R01 pretends to execute a learner.");
        Check((await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports")).Total == 0, "Empty database invented a report.");
        Check((await Get<H2MinutesPage<H2MinutesTestDefinition>>(client, Definitions)).Total == 0, "Empty database invented a definition.");
        var request = new H2MinutesCreateDefinition("h2-idempotent", "  Ridge – sezon içi  ", "  Geçmiş rolün katkısını sınar.  ", "ridge", 0);
        var first = await Create(client, request);
        Check(first.Title == "Ridge – sezon içi" && first.Purpose == "Geçmiş rolün katkısını sınar." && first.Status == "definition_saved", "Input normalization or saved-only status changed.");
        Check(first.Protocol.TrainingHistory == "current_season_before_game_day" && first.Protocol.FirstGameDayPolicy == "reference_only_when_no_current_season_training", "Caller changed the fixed daily protocol.");
        var replay = await Create(client, request);
        Check(JsonSerializer.Serialize(replay, Json) == JsonSerializer.Serialize(first, Json), "Retry created a new definition or changed timestamp precision.");
        Check(JsonSerializer.Serialize(await Get<H2MinutesTestDefinition>(client, Definitions + "/" + first.Id), Json) == JsonSerializer.Serialize(first, Json), "Reload changed saved definition.");
        await Error(client, HttpMethod.Post, Definitions, HttpStatusCode.Conflict, request with { Title = "Changed" });
        foreach (var invalid in new[]
        {
            request with { Title = " " }, request with { Purpose = "" }, request with { Model = "xgboost" },
            request with { CardWindow = 7 }, request with { IdempotencyKey = "" }, request with { Title = new string('x', 161) }
        }) await Error(client, HttpMethod.Post, Definitions, HttpStatusCode.BadRequest, invalid);
        foreach (var model in new[] { "random_forest", "catboost", "ebm" })
        {
            var row = await Create(client, request with { IdempotencyKey = "test-" + model, Model = model, CardWindow = 10 });
            Check(row.Model == model, "An approved model could not be saved.");
        }
        var races = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Create(client, request with { IdempotencyKey = "h2-race" })));
        Check(races.Select(x => x.Id).Distinct().Count() == 1, "Concurrent retries created duplicate definitions.");
        Check((await Get<H2MinutesPage<H2MinutesTestDefinition>>(client, Definitions + "?page=2&pageSize=2")).Items.Count == 2, "Definition pagination changed.");
        foreach (var path in new[] { Definitions + "?page=0", "/api/reports?pageSize=101" }) await Error(client, HttpMethod.Get, path, HttpStatusCode.BadRequest);
        await Error(client, HttpMethod.Get, Definitions + "/" + Guid.NewGuid(), HttpStatusCode.NotFound);
        await Error(client, HttpMethod.Put, Definitions + "/" + first.Id, HttpStatusCode.MethodNotAllowed, request);
        Check((await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports")).Total == 0, "Saving a definition manufactured numeric results.");
        var report = await SeedReport(services, connection);
        var page = await Get<H2MinutesPage<H2MinutesReportListItem>>(client, "/api/reports");
        Check(page.Items.Count == 1 && page.Items[0].Id == report.Id && page.Items[0].Title == report.Title, "Report titles were not listed.");
        using (var raw = JsonDocument.Parse(await client.GetStringAsync("/api/reports")))
            Check(raw.RootElement.GetProperty("items")[0].EnumerateObject().Select(x => x.Name).Order().SequenceEqual(new[] { "id", "title" }), "List exposed full report payload instead of title-only metadata.");
        var actual = await Get<H2MinutesReport>(client, "/api/reports/" + report.Id);
        Check(actual.Metrics?.MaeSeconds == 100 && actual.SeasonResults.Count == 4 && actual.TestDefinition.Model == "ridge", "Report details lost numeric results or definition provenance.");
        await Error(client, HttpMethod.Post, "/api/reports", HttpStatusCode.MethodNotAllowed, actual);
        await Error(client, HttpMethod.Delete, "/api/reports/" + actual.Id, HttpStatusCode.MethodNotAllowed);
        await Error(client, HttpMethod.Get, "/api/reports/" + Guid.NewGuid(), HttpStatusCode.NotFound);
        await using (var db = Context(connection))
        {
            Check(await db.Games.CountAsync() == 0 && await db.PlayerDailyStates.CountAsync() == 0, "Definition/report browsing wrote or required source data.");
            var row = await db.H2MinutesReports.SingleAsync(x => x.Id == report.Id);
            row.PayloadJson += " "; await db.SaveChangesAsync();
        }
        await Error(client, HttpMethod.Get, "/api/reports/" + report.Id, HttpStatusCode.Conflict);
        foreach (var malformed in new[]
        {
            report with { Metrics = null },
            report with { SeasonResults = Array.AsReadOnly(new H2MinutesSeasonReport[] { null! }) },
            report with { SeasonResults = Array.AsReadOnly(new[] { new H2MinutesSeasonReport(2023, null!) }) },
            report with { Notes = Array.AsReadOnly(new string[] { null! }) },
            report with { Metrics = report.Metrics! with { MaeSeconds = -1 } }
        })
        {
            await using var db = Context(connection);
            var row = await db.H2MinutesReports.SingleAsync(x => x.Id == report.Id);
            row.PayloadJson = JsonSerializer.Serialize(malformed, Json);
            row.PayloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.PayloadJson))).ToLowerInvariant();
            await db.SaveChangesAsync();
            await Error(client, HttpMethod.Get, "/api/reports/" + report.Id, HttpStatusCode.Conflict);
        }
        await VerifyInventory(client, connection);
        R04AnalysisVerification.Run();
        R05AnalysisVerification.Run();
        await VerifySnapshotHttp(client, services, connection);
        await VerifyR04Http(client, services, connection);
        await VerifyTrendPublication(client, services, connection);
        await VerifyDeviationPublication(client, services);
        await VerifyFoulPublication(client, services);
        await VerifyPerformancePublication(client, services);
        await VerifyComparisonRequests(client,connection);
        await VerifyResearchPublication(client, connection);
        await VerifyAllocationArchive(client, connection);
        await VerifyAblationArchive(client, connection);
        await VerifyTuningArchive(client, connection);
        await VerifyUsageArchive(client, connection);
        await VerifyHurdleExperiments(client,connection);
    }

    private static async Task<H2MinutesReport> SeedReport(IServiceProvider services, string connection)
    {
        await using var scope = services.CreateAsyncScope();
        var definition = await scope.ServiceProvider.GetRequiredService<IH2MinutesStudyService>().CreateDefinitionAsync(
            new("isolated-report-definition", "İzole doğrulama – Ridge", "Yalnız geçici test veritabanında rapor gösterimini doğrular.", "ridge", 10), CancellationToken.None);
        var stamp = new DateTimeOffset(2026, 11, 11, 12, 0, 0, TimeSpan.Zero);
        var seasonMetrics = new H2MinutesReportMetrics(10, 200, 1, 100, 120, -5, 120, 16.6666666667, 1000, .8, 190, 10);
        var totals = new H2MinutesReportMetrics(40, 800, 4, 100, 120, -5, 120, 16.6666666667, 4000, .8, 760, 40);
        var report = new H2MinutesReport(Guid.NewGuid(), "İzole doğrulama – sayısal rapor", definition.Purpose,
            stamp, "completed", definition, definition.Protocol, totals,
            Array.AsReadOnly(new[] { 2023, 2024, 2025, 2026 }.Select(year => new H2MinutesSeasonReport(year, seasonMetrics)).ToArray()),
            Array.AsReadOnly(new[] { "Bu sayısal fixture yalnız izole doğrulama verisidir; gerçek model çalışması değildir." }));
        var payload = JsonSerializer.Serialize(report, Json);
        await using var db = Context(connection);
        db.H2MinutesReports.Add(new H2MinutesReportRecord
        {
            Id = report.Id, TestDefinitionId = definition.Id, Title = report.Title, Status = report.Status,
            CreatedAt = stamp, PayloadJson = payload, PayloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload))).ToLowerInvariant()
        });
        await db.SaveChangesAsync(); return report;
    }

    private static WebApplication App(string connection)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ApplicationName = typeof(H2MinutesStudiesController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection });
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddControllers().AddApplicationPart(typeof(H2MinutesStudiesController).Assembly);
        var app = builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>();
        app.MapGet("/health/database", () => "Healthy"); app.MapControllers(); return app;
    }
    private static NbaDbContext Context(string connection)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); return new(options.Options);
    }
    private static async Task<H2MinutesTestDefinition> Create(HttpClient client, H2MinutesCreateDefinition request)
    {
        using var response = await client.PostAsJsonAsync(Definitions, request);
        Check(response.StatusCode == HttpStatusCode.Created, "Definition POST did not return Created: " + await response.Content.ReadAsStringAsync());
        Check(response.Headers.CacheControl?.NoStore == true && response.Headers.Location is not null, "Definition POST lost no-store or canonical Location.");
        return (await response.Content.ReadFromJsonAsync<H2MinutesTestDefinition>(Json))!;
    }
    private static async Task<T> Get<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path);
        Check(response.StatusCode == HttpStatusCode.OK, "GET failed: " + path + " " + await response.Content.ReadAsStringAsync());
        Check(response.Headers.CacheControl?.NoStore == true, "GET lost no-store.");
        return (await response.Content.ReadFromJsonAsync<T>(Json))!;
    }
    private static async Task Error(HttpClient client, HttpMethod method, string path, HttpStatusCode status, object? body = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = body is null ? null : JsonContent.Create(body) };
        using var response = await client.SendAsync(request);
        Check(response.StatusCode == status, $"{method} {path}: expected {status}, received {response.StatusCode}.");
        if (status != HttpStatusCode.MethodNotAllowed) Check(response.Headers.CacheControl?.NoStore == true, "Error response lost no-store.");
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message); _checks++;
    }
}

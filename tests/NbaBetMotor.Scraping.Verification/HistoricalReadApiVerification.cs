using System.Data;
using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NbaBetMotor.Api.Controllers;
using NbaBetMotor.Api.Services;
using NbaBetMotor.Application;
using NbaBetMotor.Application.PlayerCards;
using NbaBetMotor.Application.PlayerCards.Generation;
using NbaBetMotor.Application.PlayerCards.Historical;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

/// <summary>Real HTTP browsing without a hosted worker, using actual frozen synthetic datasets in a disposable database.</summary>
internal static class HistoricalReadApiVerification
{
    private const string Prefix = "nba_scrape_workflow_test_";
    private const string Root = "/api/player-cards/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static int _checks;

    public static async Task RunAsync(string connectionString)
    {
        var settings = new NpgsqlConnectionStringBuilder(connectionString);
        if (settings.Database?.StartsWith(Prefix, StringComparison.Ordinal) != true)
            throw new InvalidOperationException("Historical read API checks require an isolated workflow database.");
        _checks = 0;
        var name = Prefix + "hreadapi_" + Guid.NewGuid().ToString("N")[..10];
        await using var admin = new NpgsqlConnection(connectionString); await admin.OpenAsync();
        await using (var create = new NpgsqlCommand($"CREATE DATABASE {name} TEMPLATE template0", admin)) await create.ExecuteNonQueryAsync();
        settings.Database = name;
        var isolated = settings.ConnectionString;
        try
        {
            await using (var db = Context(isolated)) await db.Database.MigrateAsync();
            await using var seed = Provider(isolated);
            var fixture = await HistoricalPlayerDayVerification.SeedAsync(isolated, seed);
            await using (var db = Context(isolated))
            {
                db.Seasons.Add(new Season { StartYear = 2026, EndYear = 2027, Label = "Read API current" });
                await db.SaveChangesAsync();
            }
            var source = new Manifest(fixture);
            var probe = new QueryProbe();
            await using var app = App(isolated, source, probe);
            try
            {
                await app.StartAsync();
                using var client = new HttpClient
                {
                    BaseAddress = new(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()),
                    Timeout = TimeSpan.FromSeconds(20)
                };
                await VerifyEmptyBrowsing(isolated, app.Services, client, source, fixture);
                var frozen = await Call(app.Services, async s => (await s.GetRequiredService<IHistoricalCardSourceService>().CaptureAsync(2024)).Source);
                var main = await Call(app.Services, s => s.GetRequiredService<IHistoricalDatasetQueue>()
                    .EnqueueAsync(new(2024, frozen.SourceId, fixture.PublicationId, Day(1), Day(7), "read-api-main")));
                await VerifyPendingBrowsing(isolated, client, main, fixture);
                Check(await Call(app.Services, s => s.GetRequiredService<IHistoricalDatasetJobProcessor>().ProcessNextAsync(CancellationToken.None)) == main.JobId,
                    "The API fixture did not execute the requested frozen preparation.");
                var preparedBefore = await Fingerprint(isolated);
                var prepared = await Get<HistoricalJobReadInfo>(client, $"historical-jobs/{main.JobId}");
                Check(prepared.Status == "prepared" && prepared.DatasetStatus == "building" && prepared.ReadyDayCount == 5
                    && prepared.ReadyPlayerDayCount == 13 && prepared.ManifestHash is null,
                    "Prepared progress incorrectly exposed publication success or lost its completed player/day scope.");
                await Error(client, Detail(main.Dataset.DatasetId, fixture.Known, 3), HttpStatusCode.Conflict, "historical_dataset_not_published");
                Check(await Fingerprint(isolated) == preparedBefore, "Prepared metadata/conflict browsing changed stored state.");
                var publication = await Call(app.Services, s => s.GetRequiredService<IHistoricalDatasetPublicationService>().PublishAsync(main.JobId));
                var newer = await Prepared(app.Services, frozen.SourceId, fixture.PublicationId, 2, 5, "read-api-newer");
                await Call(app.Services, s => s.GetRequiredService<IHistoricalDatasetPublicationService>().PublishAsync(newer.JobId));
                var stopped = await Call(app.Services, s => s.GetRequiredService<IHistoricalDatasetQueue>()
                    .EnqueueAsync(new(2024, frozen.SourceId, fixture.PublicationId, Day(3), Day(4), "read-api-cancelled")));
                await Call(app.Services, s => s.GetRequiredService<IHistoricalDatasetQueue>().CancelAsync(stopped.JobId));
                var legacy = await LegacyPublication(isolated, app.Services, frozen.SourceId, fixture.PublicationId);
                var before = await Fingerprint(isolated);
                await VerifyPublishedBrowsing(client, app.Services, main, newer, stopped, publication, fixture);
                await VerifyQueries(app.Services, probe, main.Dataset.DatasetId);
                await VerifyErrors(client, main.Dataset.DatasetId, fixture, legacy);
                Check(await Fingerprint(isolated) == before,
                    "Successful/rejected GETs, refreshes, cursor reads or HTTP mutation attempts changed stored rows.");
                var original = await Get<HistoricalPlayerDayReadDetail>(client, Detail(main.Dataset.DatasetId, fixture.Known, 3));
                var originalDays = await Get<HistoricalDatasetDaysReadPage>(client, $"historical-datasets/{main.Dataset.DatasetId}/days");
                await Sql(isolated, $"UPDATE nba.games SET game_date='2024-01-12' WHERE game_id={fixture.Games[1]}; UPDATE nba.data_review_cases SET status='approved',approved_at=now() WHERE review_id={fixture.ReviewId}; UPDATE nba.players SET full_name='Read API renamed display' WHERE player_id={fixture.Known};");
                var corrected = await Fingerprint(isolated);
                var replay = await Get<HistoricalPlayerDayReadDetail>(client, Detail(main.Dataset.DatasetId, fixture.Known, 3));
                var days = await Get<HistoricalDatasetDaysReadPage>(client, $"historical-datasets/{main.Dataset.DatasetId}/days");
                var labels = await Get<HistoricalDayPlayersReadPage>(client, $"historical-datasets/{main.Dataset.DatasetId}/days/2024-01-03/players?playerId={fixture.Known}");
                Check(Serialize(replay) == Serialize(original) && Serialize(days) == Serialize(originalDays),
                    "Historical HTTP details switched to canonical corrections or a newer dataset instead of the selected frozen version.");
                Check(labels.Players.Items.Single().PlayerName == "Read API renamed display"
                    && labels.Players.Items.Single().ResultHash == original.Value.ResultHash,
                    "A current presentation label changed historical numeric identity or failed to remain a display-only field.");
                Check(await Fingerprint(isolated) == corrected, "Frozen API replay after canonical corrections wrote rows.");
            }
            finally { await app.StopAsync(); }
        }
        finally
        {
            await using var drop = new NpgsqlCommand($"DROP DATABASE {name} WITH (FORCE)", admin); await drop.ExecuteNonQueryAsync();
        }
        Console.WriteLine($"Historical read API verification passed: {_checks} isolated checks for read-only HTTP browsing, frozen pending calendars, bounded pagination, typed details, publication gates, cursors and unchanged data.");
    }

    private static async Task VerifyEmptyBrowsing(string connection, IServiceProvider services, HttpClient client,
        Manifest source, HistoricalPlayerDayVerification.Fixture fixture)
    {
        var before = await Fingerprint(connection);
        var options = await Get<HistoricalReadOptions>(client, "historical-options");
        Check(options.CurrentSeasonEndYear == 2027 && options.SelectedSeasonEndYear is null && options.References is null
            && options.Seasons.Single(x => x.SeasonEndYear == 2024) is { IsPastSeason: true, ReferencePublicationCount: 1, ReadySourceCount: 0, DatasetCount: 0 }
            && !options.Seasons.Single(x => x.SeasonEndYear == 2027).IsPastSeason,
            "Season options depended on existing historical production or mixed completed/current seasons and references.");
        var selected = await Get<HistoricalReadOptions>(client, "historical-options?seasonEndYear=2024&pageSize=1");
        Check(selected.SelectedSeasonEndYear == 2024 && selected.References is { Total: 1, PageSize: 1 }
            && selected.References.Items.Single().PublicationId == fixture.PublicationId
            && selected.References.Items.All(x => x.PublicationId != fixture.DraftPublicationId),
            "Reference options lost the exact full previous annual publication or exposed a draft.");
        var referenceEnd = await Get<HistoricalReadOptions>(client, "historical-options?seasonEndYear=2024&page=2&pageSize=1");
        Check(referenceEnd.References is { Total: 1 } && referenceEnd.References.Items.Count == 0,
            "Reference pagination changed its total or ignored the requested page.");
        var datasets = await Get<HistoricalReadPage<HistoricalDatasetReadInfo>>(client, "historical-datasets");
        var jobs = await Get<HistoricalReadPage<HistoricalJobReadInfo>>(client, "historical-jobs");
        Check(datasets.Total == 0 && datasets.Items.Count == 0 && jobs.Total == 0 && jobs.Items.Count == 0,
            "Empty historical browsing invented a dataset or production job.");
        var preview = await Get<HistoricalSourcePreview>(client, $"historical-jobs/preview?seasonEndYear=2024&referencePublicationId={fixture.PublicationId}");
        Check(preview.CanCapture && preview.Status == "ready" && preview.ExistingSourceId is null
            && preview.Coverage is { MatchDayCount: 5, ExpectedPlayerDayCount: 13 } && preview.Warnings.Count > 0,
            "Read-only source preview did not report its unsaved exact historical scope.");
        source.Missing = true;
        var waiting = await Get<HistoricalSourcePreview>(client, $"historical-jobs/preview?seasonEndYear=2024&referencePublicationId={fixture.PublicationId}");
        source.Missing = false;
        Check(!waiting.CanCapture && waiting.ErrorCode is not null && waiting.Coverage is null,
            "Missing source evidence was presented as a capturable empty season.");
        var draft = await Get<HistoricalSourcePreview>(client, $"historical-jobs/preview?seasonEndYear=2024&referencePublicationId={fixture.DraftPublicationId}");
        Check(!draft.CanCapture && draft.ErrorCode == "historical_reference_missing", "Source preview accepted a draft as a fixed previous annual reference.");
        Check(await Fingerprint(connection) == before, "Options, lists or scope preview generated a profile, snapshot, source, job or result.");
    }

    private static async Task VerifyPendingBrowsing(string connection, HttpClient client, HistoricalDatasetJobInfo main,
        HistoricalPlayerDayVerification.Fixture fixture)
    {
        var before = await Fingerprint(connection);
        var header = await Get<HistoricalDatasetReadInfo>(client, $"historical-datasets/{main.Dataset.DatasetId}");
        var job = await Get<HistoricalJobReadInfo>(client, $"historical-jobs/{main.JobId}");
        Check(header.Status == "building" && header.ExpectedDayCount == 5 && header.ExpectedPlayerDayCount == 13
            && header.ReadyDayCount == 0 && header.ReadyPlayerDayCount == 0 && header.ManifestHash is null && header.PublicationJobId is null
            && job.Status == "queued" && job.DatasetId == header.DatasetId && job.DatasetHash == header.DatasetHash,
            "Pending browsing changed preparation state or lost pinned progress/dependencies.");
        var page1 = await Get<HistoricalDatasetDaysReadPage>(client, $"historical-datasets/{header.DatasetId}/days?pageSize=2");
        var page2 = await Get<HistoricalDatasetDaysReadPage>(client, $"historical-datasets/{header.DatasetId}/days?page=2&pageSize=2");
        Check(page1.Days.Total == 5 && page1.Days.Items.Select(x => x.AsOfDateExclusive).SequenceEqual(new[] { Day(1), Day(2) })
            && page2.Days.Items.Select(x => x.AsOfDateExclusive).SequenceEqual(new[] { Day(3), Day(4) })
            && page1.Days.Items.Concat(page2.Days.Items).All(x => x.Status == "pending" && x.ExpectedPlayerCount is null && x.StoredPlayerCount == 0),
            "The pending day API hid unmaterialized frozen dates, included non-game dates or invented materialized counts.");
        var day = await Get<HistoricalDatasetDayReadInfo>(client, $"historical-datasets/{header.DatasetId}/days/2024-01-01");
        Check(day.GameCount == 1 && day.ExcludedGameCount == 1 && day.Status == "pending",
            "Whole-game review exclusion erased its frozen pending calendar day.");
        var players = await Get<HistoricalDayPlayersReadPage>(client, $"historical-datasets/{header.DatasetId}/days/2024-01-02/players");
        Check(players.Day.Status == "pending" && players.Players.Total == 0 && players.Players.Items.Count == 0,
            "An unmaterialized day returned future or fabricated player states.");
        await Error(client, Detail(header.DatasetId, fixture.Known, 3), HttpStatusCode.Conflict, "historical_dataset_not_published");
        await Error(client, $"historical-datasets/{header.DatasetId}/model-batch?fromDate=2024-01-01&toDate=2024-01-07", HttpStatusCode.Conflict, "historical_dataset_not_published");
        await Error(client, $"historical-datasets/{header.DatasetId}/days/2024-01-06", HttpStatusCode.NotFound);
        await Error(client, $"historical-datasets/{header.DatasetId}/days/2024-01-08", HttpStatusCode.BadRequest);
        Check(await Fingerprint(connection) == before, "Pending calendar/job/player browsing started a worker or wrote day rows.");
    }

    private static async Task VerifyPublishedBrowsing(HttpClient client, IServiceProvider services, HistoricalDatasetJobInfo main,
        HistoricalDatasetJobInfo newer, HistoricalDatasetJobInfo stopped, HistoricalDatasetPublicationInfo publication,
        HistoricalPlayerDayVerification.Fixture fixture)
    {
        var id = main.Dataset.DatasetId;
        var first = await Get<HistoricalReadPage<HistoricalDatasetReadInfo>>(client, "historical-datasets?seasonEndYear=2024&status=published&pageSize=1");
        var second = await Get<HistoricalReadPage<HistoricalDatasetReadInfo>>(client, "historical-datasets?seasonEndYear=2024&status=published&page=2&pageSize=1");
        Check(first.Total == 3 && first.Items.Count == 1 && second.Items.Count == 1 && first.Items[0].DatasetId > second.Items[0].DatasetId,
            "Dataset filters, SQL pagination or deterministic descending identities changed.");
        var header = await Get<HistoricalDatasetReadInfo>(client, $"historical-datasets/{id}");
        Check(header.Status == "published" && header.ManifestHash == publication.ManifestHash && header.PublicationJobId == main.JobId
            && header.ReadyDayCount == 5 && header.ReadyPlayerDayCount == 13 && header.SourceId == main.Dataset.SourceId
            && header.ReferencePublicationId == fixture.PublicationId && header.ProfileId == main.Dataset.ProfileId,
            "Published dataset header lost its immutable identity, exact dependencies or sealed progress.");
        var success = await Get<HistoricalReadPage<HistoricalJobReadInfo>>(client, $"historical-jobs?seasonEndYear=2024&datasetId={id}&status=succeeded&pageSize=1");
        var cancelled = await Get<HistoricalReadPage<HistoricalJobReadInfo>>(client, "historical-jobs?status=cancelled");
        Check(success.Total == 1 && success.Items.Single().JobId == main.JobId && success.Items.Single().ManifestHash == publication.ManifestHash
            && cancelled.Total == 1 && cancelled.Items.Single().JobId == stopped.JobId,
            "Job status/dataset filters borrowed another attempt or lost a terminal audit row.");
        var latestJob = await Get<HistoricalReadPage<HistoricalJobReadInfo>>(client, "historical-jobs?pageSize=1");
        var previousJob = await Get<HistoricalReadPage<HistoricalJobReadInfo>>(client, "historical-jobs?page=2&pageSize=1");
        Check(latestJob.Total == 3 && latestJob.Items.Single().JobId == stopped.JobId
            && previousJob.Items.Single().JobId == newer.JobId,
            "Job pagination ignored the page or lost stable descending attempt identities.");
        var job = await Get<HistoricalJobReadInfo>(client, $"historical-jobs/{main.JobId}");
        Check(job.Status == "succeeded" && job.LastCompletedDate == Day(5) && job.DatasetId == id
            && job.ReadyDayCount == 5 && job.ReadyPlayerDayCount == 13 && job.CompletedAt.HasValue,
            "Job detail did not preserve the exact succeeded owner's checkpoint and calculation audit.");
        var days = await Get<HistoricalDatasetDaysReadPage>(client, $"historical-datasets/{id}/days");
        Check(days.DatasetHash == header.DatasetHash && days.ManifestHash == header.ManifestHash && days.Days.Total == 5
            && days.Days.Items.Select(x => x.ExpectedPlayerCount).SequenceEqual(new int?[] { 2, 2, 2, 3, 4 })
            && days.Days.Items.All(x => x.Status == "ready" && x.ReadyAt.HasValue && x.StoredPlayerCount == x.ExpectedPlayerCount),
            "Ready day browsing lost complete materialized scope or the publication pin.");
        var p1 = await Get<HistoricalDayPlayersReadPage>(client, $"historical-datasets/{id}/days/2024-01-03/players?pageSize=1");
        var p2 = await Get<HistoricalDayPlayersReadPage>(client, $"historical-datasets/{id}/days/2024-01-03/players?page=2&pageSize=1");
        Check(p1.Players.Total == 2 && p1.Players.Items.Single().PlayerId < p2.Players.Items.Single().PlayerId
            && p1.ManifestHash == header.ManifestHash && p1.Players.Items.All(x => x.InputHash.Length == 64 && x.ResultHash.Length == 64),
            "Player metadata pagination lost deterministic identity order, total or frozen dependency hashes.");
        var selected = await Get<HistoricalDayPlayersReadPage>(client, $"historical-datasets/{id}/days/2024-01-02/players?playerId={fixture.Newcomer}");
        Check(selected.Players.Total == 0 && selected.Players.Items.Count == 0,
            "A metadata filter exposed a newcomer known only through a fully excluded roster.");
        Check(p1.Players.Items.All(x => x.ExcludedPlayerGames is null),
            "Historical metadata reported unknown excluded-player membership as a real zero.");
        var absent = await Get<HistoricalDayPlayersReadPage>(client, $"historical-datasets/{id}/days/2024-01-01/players?playerId={fixture.Future}");
        Check(absent.Players.Total == 0 && absent.Players.Items.Count == 0, "An early metadata filter fell back to future player history.");
        var detail = await Get<HistoricalPlayerDayReadDetail>(client, Detail(id, fixture.Known, 3));
        var direct = await Call(services, s => s.GetRequiredService<IHistoricalModelReader>().ReadAsync(new(id, Day(3), Day(3), [fixture.Known])));
        Check(detail.ReadContractVersion == HistoricalModelReadContract.Version && Serialize(detail.Dataset) == Serialize(direct.Dataset)
            && Serialize(detail.Value) == Serialize(direct.Items.Single())
            && detail.Value.Windows[0].Halves[CardScope.H1].Metrics["ast"].Total is null
            && detail.Value.Windows[0].Halves[CardScope.H1].Metrics["stl"].Total == 0m,
            "HTTP typed detail changed decimal/null/zero values, historical H1/H2 or publication identity.");
        var missing = await Get<HistoricalPlayerDayReadDetail>(client, Detail(id, fixture.Newcomer, 4));
        Check(missing.Value.ReferenceStatus == "annual_reference_missing" && missing.Value.AnnualCardId is null,
            "Typed detail replaced a missing personal annual with a current reference.");
        var basePath = $"historical-datasets/{id}/model-batch?fromDate=2024-01-01&toDate=2024-01-07&batchSize=2";
        var batch = await Get<ModelBatch>(client, basePath);
        Check(batch.NextCursor is { Length: > 0 } && batch.Items.Count == 2 && batch.Dataset.ManifestHash == header.ManifestHash,
            "The bulk HTTP path did not return a bounded publication-bound transport cursor.");
        var rows = new List<HistoricalModelPlayerDay>(batch.Items);
        var cursor = batch.NextCursor;
        var steps = 0;
        while (cursor is not null)
        {
            var page = await Get<ModelBatch>(client, basePath + "&cursor=" + Uri.EscapeDataString(cursor));
            rows.AddRange(page.Items); cursor = page.NextCursor;
            Check(++steps < 15 && page.Dataset.ManifestHash == header.ManifestHash && page.Items.Count <= 2,
                "The HTTP cursor did not advance or switched the selected publication.");
        }
        var all = await Call(services, s => s.GetRequiredService<IHistoricalModelReader>().ReadAsync(new(id, Day(1), Day(7))));
        Check(rows.Select(x => x.PlayerDayId).Distinct().Count() == 13 && Serialize(rows) == Serialize(all.Items),
            "HTTP cursor transport skipped, duplicated, reordered or altered ready typed player rows.");
        var replay = await Get<ModelBatch>(client, basePath);
        Check(Serialize(batch) == Serialize(replay), "Refreshing a published batch created a different cursor or feature result.");
        await Error(client, basePath + "&expectedManifestHash=" + new string('0', 64), HttpStatusCode.Conflict, "historical_manifest_mismatch");
        await Error(client, basePath + "&expectedManifestHash=invalid", HttpStatusCode.BadRequest);
        await Error(client, $"historical-datasets/{newer.Dataset.DatasetId}/model-batch?fromDate=2024-01-02&toDate=2024-01-05&cursor={Uri.EscapeDataString(batch.NextCursor!)}", HttpStatusCode.BadRequest);
        await Error(client, basePath + "&cursor=%25invalid", HttpStatusCode.BadRequest);
        await Error(client, basePath + "&cursor=" + new string('a', 1025), HttpStatusCode.BadRequest);
        await Error(client, basePath + "&cursor=" + Uri.EscapeDataString(batch.NextCursor!) + $"&playerIds={fixture.Known}", HttpStatusCode.BadRequest);
        var expected = await Get<ModelBatch>(client, basePath + "&expectedManifestHash=" + publication.ManifestHash);
        Check(Serialize(expected) == Serialize(batch), "A matching manifest changed otherwise identical bulk output.");
        var playerBatch = await Get<ModelBatch>(client, $"historical-datasets/{id}/model-batch?fromDate=2024-01-01&toDate=2024-01-07&playerIds={fixture.Known}&playerIds={fixture.Known}");
        Check(playerBatch.Items.Count == 5 && playerBatch.Items.All(x => x.PlayerId == fixture.Known) && playerBatch.NextCursor is null,
            "Explicit repeated player filters were lost or treated as the omitted all-player selection.");
    }

    private static async Task VerifyQueries(IServiceProvider provider, QueryProbe probe, long id)
    {
        probe.Reset();
        await Call(provider, s => s.GetRequiredService<IHistoricalReadQueryService>().GetOptionsAsync());
        Check(probe.ReadCommands.Count == 4 && probe.ReadCommands.All(c => c.Isolation == IsolationLevel.RepeatableRead && c.ReadOnly == "on"),
            "Season options used per-season queries or lost a read-only consistent snapshot.");
        probe.Reset();
        await Call(provider, s => s.GetRequiredService<IHistoricalReadQueryService>().GetOptionsAsync(2024, pageSize: 1));
        Check(probe.ReadCommands.Count == 6 && probe.ReadCommands.Any(c => c.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)),
            "Selected reference options did not use a bounded constant-size SQL query plan.");
        probe.Reset();
        await Call(provider, s => s.GetRequiredService<IHistoricalReadQueryService>().GetDatasetsAsync(new(PageSize: 1)));
        var small = probe.ReadCommands.Count;
        Check(probe.ReadCommands.All(c => c.Isolation == IsolationLevel.RepeatableRead && c.ReadOnly == "on"),
            "Metadata listing did not execute in PostgreSQL read-only repeatable-read.");
        Check(probe.ReadCommands.Any(c => c.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)) && small == 2,
            "Dataset list was not SQL bounded or performed repeated per-dataset reads.");
        probe.Reset();
        await Call(provider, s => s.GetRequiredService<IHistoricalReadQueryService>().GetDatasetsAsync(new(PageSize: 100)));
        Check(probe.ReadCommands.Count == small, "Dataset query count increased with returned metadata rows.");
        foreach (var (expectedQueries, read) in new (int, Func<Task>)[]
        {
            (2, async () => { await Call(provider, s => s.GetRequiredService<IHistoricalReadQueryService>().GetJobsAsync(new(PageSize: 1))); }),
            (3, async () => { await Call(provider, s => s.GetRequiredService<IHistoricalReadQueryService>().GetDaysAsync(id, pageSize: 1)); }),
            (4, async () => { await Call(provider, s => s.GetRequiredService<IHistoricalReadQueryService>().GetPlayersAsync(id, Day(3), pageSize: 1)); })
        })
        {
            probe.Reset(); await read();
            Check(probe.ReadCommands.Count == expectedQueries && probe.ReadCommands.All(c => c.Isolation == IsolationLevel.RepeatableRead && c.ReadOnly == "on"),
                "Historical browsing performed an unbounded query fan-out or lost its consistent read-only snapshot.");
            Check(probe.ReadCommands.Any(c => c.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)),
                "A historical list did not apply SQL pagination before materialization.");
            Check(probe.ReadCommands.All(c => !c.Sql.Contains("payload_json", StringComparison.OrdinalIgnoreCase)
                && !c.Sql.Contains("card_input_rows", StringComparison.OrdinalIgnoreCase)
                && !c.Sql.Contains("roster_player_ids", StringComparison.OrdinalIgnoreCase)
                && !c.Sql.Contains("historical_player_window_halves", StringComparison.OrdinalIgnoreCase)),
                "Metadata browsing loaded raw facts, whole source rosters or numeric/JSON result payloads.");
        }
        await using var scope = provider.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        await scope.ServiceProvider.GetRequiredService<IHistoricalReadQueryService>().GetDatasetAsync(id);
        Check(!context.ChangeTracker.Entries().Any() && context.Database.CurrentTransaction is null,
            "Browsing retained EF-tracked entities or an open read transaction.");
    }

    private static async Task VerifyErrors(HttpClient client, long id, HistoricalPlayerDayVerification.Fixture fixture, long legacy)
    {
        foreach (var path in new[]
        {
            "historical-options?page=0", "historical-options?pageSize=101", "historical-options?seasonEndYear=1946",
            "historical-datasets?status=unknown", "historical-datasets?page=0", "historical-datasets?pageSize=101",
            "historical-datasets?seasonEndYear=9999", "historical-jobs?status=unknown", "historical-jobs?datasetId=0",
            "historical-jobs?pageSize=0", "historical-datasets/0", "historical-jobs/0",
            $"historical-datasets/{id}/days?page=0", $"historical-datasets/{id}/days?pageSize=101",
            $"historical-datasets/{id}/days/invalid", $"historical-datasets/{id}/days/2024-01-03/players?playerId=0",
            $"historical-datasets/{id}/days/2024-01-03/players?pageSize=101", Detail(id, 0, 3),
            $"historical-datasets/{id}/model-batch?fromDate=2024-01-03&toDate=2024-01-01",
            $"historical-datasets/{id}/model-batch?fromDate=2024-01-01&toDate=2024-01-07&batchSize=251",
            $"historical-datasets/{id}/model-batch?fromDate=2024-01-01",
            $"historical-datasets/{id}/model-batch?fromDate=2024-01-01&toDate=2024-01-07&cursor=bnVsbA",
            $"historical-datasets/{id}/model-batch?fromDate=2024-01-01&toDate=2024-01-07&playerIds=",
            $"historical-datasets/{id}/model-batch?fromDate=2024-01-01&toDate=2024-01-07&playerIds.index=x",
            "historical-jobs/preview?seasonEndYear=2024",
            "historical-jobs/preview?seasonEndYear=2027&referencePublicationId=1"
        }) await Error(client, path, HttpStatusCode.BadRequest);
        foreach (var path in new[]
        {
            "historical-datasets/9223372036854775807", "historical-jobs/9223372036854775807",
            $"historical-datasets/{id}/days/2024-01-06", Detail(id, long.MaxValue, 3), Detail(id, fixture.Future, 1)
        }) await Error(client, path, HttpStatusCode.NotFound);
        await Error(client, Detail(legacy, fixture.Known, 1), HttpStatusCode.Conflict, "historical_dataset_not_published");
        // Task14 adds a separate producer controller; this read-only host deliberately never starts its worker.
        using var response = await client.PostAsJsonAsync(Root + "historical-jobs", new
        {
            seasonEndYear = 2024, sourceId = 1, referencePublicationId = 1,
            fromDate = "2024-01-01", toDate = "2024-01-05", idempotencyKey = "read-host-worker-unavailable"
        });
        Check(response.StatusCode == HttpStatusCode.ServiceUnavailable && response.Headers.CacheControl?.NoStore is true,
            "The read-only host admitted production without a ready worker.");
    }

    private static async Task<long> LegacyPublication(string connection, IServiceProvider services, long source, long reference)
    {
        var input = await Call(services, s => s.GetRequiredService<IHistoricalCalculationInputReader>().LoadAsync(source, reference));
        var dataset = await Call(services, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>().PrepareAsync(source, reference, Day(1), Day(2)));
        foreach (var n in new[] { 1, 2 }) await Call(services, s => s.GetRequiredService<IHistoricalPlayerDatasetStore>()
            .WriteDayAsync(dataset.Dataset.DatasetId, new HistoricalPlayerDayCalculator().Calculate(input, Day(n))));
        await Sql(connection, $"UPDATE ml.historical_player_datasets SET status='published',published_at=now(),manifest_hash=repeat('c',64) WHERE dataset_id={dataset.Dataset.DatasetId}");
        return dataset.Dataset.DatasetId;
    }
    private static async Task<HistoricalDatasetJobInfo> Prepared(IServiceProvider services, long source, long reference, int from, int to, string key)
    {
        var job = await Call(services, s => s.GetRequiredService<IHistoricalDatasetQueue>().EnqueueAsync(new(2024, source, reference, Day(from), Day(to), key)));
        Check(await Call(services, s => s.GetRequiredService<IHistoricalDatasetJobProcessor>().ProcessNextAsync(CancellationToken.None)) == job.JobId,
            "A synthetic read fixture preparation was not consumed by the actual calculation processor.");
        return await Call(services, s => s.GetRequiredService<IHistoricalDatasetQueue>().GetJobAsync(job.JobId));
    }
    private static WebApplication App(string connection, Manifest source, QueryProbe probe)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        { ApplicationName = typeof(PlayerCardsController).Assembly.GetName().Name, ContentRootPath = Path.GetTempPath(), EnvironmentName = "Testing" });
        builder.WebHost.UseUrls("http://127.0.0.1:0"); builder.Logging.ClearProviders();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection });
        builder.Services.AddApplication(); builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.AddSingleton<TimeProvider>(new Clock());
        builder.Services.AddSingleton<ISeasonCardManifestBuilder>(source);
        builder.Services.AddSingleton<DailyCardJobWorker>();
        builder.Services.AddScoped<NbaDbContext>(_ => Context(connection, probe));
        builder.Services.AddControllers().AddApplicationPart(typeof(PlayerCardsController).Assembly);
        var app = builder.Build(); app.UseMiddleware<ApiExceptionMiddleware>(); app.MapControllers(); return app;
    }
    private static ServiceProvider Provider(string connection)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:NbaBetMotor"] = connection }).Build();
        var services = new ServiceCollection(); services.AddLogging(); services.AddApplication(); services.AddInfrastructure(config);
        services.AddSingleton<TimeProvider>(new Clock()); services.AddScoped<NbaDbContext>(_ => Context(connection)); return services.BuildServiceProvider();
    }
    private static NbaDbContext Context(string connection, QueryProbe? probe = null)
    {
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connection, p => p.MigrationsHistoryTable("__EFMigrationsHistory", "nba"));
        NbaDbContextOptions.AddDomainMappings(options); if (probe is not null) options.AddInterceptors(probe); return new(options.Options);
    }
    private static async Task<T> Call<T>(IServiceProvider services, Func<IServiceProvider, Task<T>> action)
    { await using var scope = services.CreateAsyncScope(); return await action(scope.ServiceProvider); }
    private static async Task<T> Get<T>(HttpClient client, string path)
    {
        using var response = await client.GetAsync(Root + path);
        Check(response.StatusCode == HttpStatusCode.OK, $"Historical GET {path} returned {response.StatusCode}.");
        Check(response.Headers.CacheControl?.NoStore is true, $"Historical GET {path} did not disable caching.");
        return await response.Content.ReadFromJsonAsync<T>(Json) ?? throw new InvalidOperationException("Historical GET response was null.");
    }
    private static async Task Error(HttpClient client, string path, HttpStatusCode expected, string? code = null)
    {
        using var response = await client.GetAsync(Root + path);
        Check(response.StatusCode == expected, $"Historical GET {path} returned {response.StatusCode}; expected {expected}.");
        Check(response.Headers.CacheControl?.NoStore is true, "Expected historical response lost its no-store policy.");
        if (code is not null)
        {
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            Check(body.RootElement.TryGetProperty("code", out var value) && value.GetString() == code,
                "Historical conflict lost its stable client-facing reason code.");
        }
    }
    private static string Detail(long dataset, long player, int day) => $"historical-datasets/{dataset}/days/2024-01-{day:00}/players/{player}";
    private static DateOnly Day(int day) => new(2024, 1, day);
    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Json);
    private static void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); _checks++; }
    private static async Task Sql(string connection, string sql)
    { await using var c = new NpgsqlConnection(connection); await c.OpenAsync(); await using var command = new NpgsqlCommand(sql, c); await command.ExecuteNonQueryAsync(); }
    private static async Task<string> Fingerprint(string connection)
    {
        await using var c = new NpgsqlConnection(connection); await c.OpenAsync();
        var tables = new List<(string Schema, string Table)>();
        await using (var command = new NpgsqlCommand("SELECT table_schema,table_name FROM information_schema.tables WHERE table_schema IN ('nba','ml') AND table_type='BASE TABLE' ORDER BY table_schema,table_name", c))
        await using (var reader = await command.ExecuteReaderAsync()) while (await reader.ReadAsync()) tables.Add((reader.GetString(0), reader.GetString(1)));
        var values = new List<string>();
        foreach (var (schema, table) in tables)
        {
            await using var command = new NpgsqlCommand("SELECT count(*)::text||':'||md5(coalesce(string_agg(h,'' ORDER BY h),'')) FROM (SELECT md5(to_jsonb(t)::text) h FROM \"" + schema + "\".\"" + table + "\" t) rows", c);
            values.Add(schema + '.' + table + ':' + (string)(await command.ExecuteScalarAsync())!);
        }
        return string.Join('|', values);
    }
    private sealed class Clock : TimeProvider
    { public override DateTimeOffset GetUtcNow() => new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero); }
    private sealed class Manifest(HistoricalPlayerDayVerification.Fixture fixture) : ISeasonCardManifestBuilder
    {
        private readonly HistoricalPlayerDayVerification.Manifest _inner = new(fixture);
        public bool Missing { get; set; }
        public Task<SeasonCardManifestReport> BuildAsync(int year, CancellationToken token = default) => Missing
            ? throw new SeasonCardSourceNotReadyException("daily_source_catalogue_missing", "Synthetic missing source") : _inner.BuildAsync(year, token);
        public Task<SeasonCardManifestReport> BuildInCurrentTransactionAsync(int year, CancellationToken token = default) => BuildAsync(year, token);
    }
    private sealed record ModelBatch(string ReadContractVersion, HistoricalModelDataset Dataset, DateOnly FromDate,
        DateOnly ToDate, IReadOnlyList<HistoricalModelPlayerDay> Items, string? NextCursor);
    private sealed record Observed(string Sql, IsolationLevel? Isolation, string? ReadOnly);
    private sealed class QueryProbe : DbCommandInterceptor
    {
        public List<Observed> ReadCommands { get; } = [];
        public void Reset() => ReadCommands.Clear();
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData data,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            string? readOnly = null;
            if (command.Transaction is NpgsqlTransaction tx && command.Connection is NpgsqlConnection c)
            {
                await using var verify = new NpgsqlCommand("SELECT current_setting('transaction_read_only')", c, tx);
                readOnly = (string)(await verify.ExecuteScalarAsync(cancellationToken))!;
            }
            ReadCommands.Add(new(command.CommandText, command.Transaction?.IsolationLevel, readOnly));
            return await base.ReaderExecutingAsync(command, data, result, cancellationToken);
        }
    }
}

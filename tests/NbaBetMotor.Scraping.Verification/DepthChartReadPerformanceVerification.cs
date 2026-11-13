using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.DepthCharts;

/// <summary>Uses the isolated listing fixture to guard result semantics and bounded database work.</summary>
internal static class DepthChartReadPerformanceVerification
{
    public static async Task RunAsync(NbaDbContext db, DepthChartService service, Probe probe)
    {
        probe.Start();
        var coverage = await service.GetCoverageAsync();
        Check(probe.Commands.Count <= 7, "Coverage reads grew per season instead of using batched reads.");
        Check(coverage.Count == 2 && coverage.Single(item => item.SeasonEndYear == 1978) is
            { KnownTeamCount: 64, BoxScoreTeamCount: 1, ChartCount: 30, ExpectedTeamCount: 60,
                CatalogStatus: "complete", LastDiscovery.DiscoveryStatus: SeasonDiscoveryStatuses.Reused }
            && coverage.Single(item => item.SeasonEndYear == 1979) is
            { KnownTeamCount: 3, BoxScoreTeamCount: 1, ChartCount: 0, CatalogStatus: "unknown" },
            "Batched coverage lost eligible seasons, latest successful catalog membership, or unknown fallback.");
        probe.Start();
        var narrow = await service.GetRunSummariesAsync(1, 1);
        var narrowQueries = probe.Commands.Count;
        Check(narrow.Items.Count == 1 && narrow.Total == 6, "Run summary total or first-page bound is wrong.");
        probe.Start();
        var all = await service.GetRunSummariesAsync(1, 25);
        Check(all.Items.Count == 6 && all.Total == 6 && probe.Commands.Count == narrowQueries && narrowQueries <= 4
            && probe.MaterializedTargets == 0 && probe.Commands.All(sql => !sql.Contains("source_snapshots")),
            "Summary history reads source evidence, materializes targets, or performs per-run queries.");
        var second = await service.GetRunSummariesAsync(2, 1);
        Check(second.Items.Single().RunId == all.Items[1].RunId
            && all.Items.Select(item => item.RunId).SequenceEqual(all.Items.Select(item => item.RunId).OrderDescending()),
            "Run summary ordering or pagination is unstable.");
        var statuses = all.Items.Single(item => item.Progress.KnownTargets == 7);
        Check(statuses.Progress is { SkippedTargets: 1, FailedTargets: 4, SavedTargets: 0, UnchangedTargets: 0 }
            && statuses.Progress.CurrentTeamSeasonId is not null, "Grouped target counts changed status meanings.");

        probe.Start();
        var status = await service.GetRunStatusAsync(statuses.RunId);
        Check(probe.Commands.Count <= 3 && probe.MaterializedTargets == 0
            && probe.Commands.All(sql => !sql.Contains("source_snapshots"))
            && JsonSerializer.Serialize(status) == JsonSerializer.Serialize(statuses)
            && !JsonSerializer.Serialize(status).Contains("\"Sources\""),
            "Polling differs from its list summary or loads full source/target evidence.");
        probe.Start();
        var full = await service.GetRunsAsync(25);
        Check(probe.Commands.Count <= 4 && full.Count == all.Items.Count
            && full.Zip(all.Items).All(pair => pair.First.RunId == pair.Second.RunId
                && JsonSerializer.Serialize(pair.First.Progress) == JsonSerializer.Serialize(pair.Second.Progress))
            && full.Any(run => run.Sources.Count > 0), "Legacy run history lost details or retained per-run queries.");
        var fullOne = await service.GetRunAsync(full.First(run => run.Sources.Count > 0).RunId);
        Check(JsonSerializer.Serialize(fullOne) == JsonSerializer.Serialize(full.Single(run => run.RunId == fullOne!.RunId)),
            "Single and batched full run detail responses differ.");

        var catalog = full.Single(run => run.Progress.KnownTargets == 60);
        probe.Start();
        var one = await service.GetRunTeamsAsync(catalog.RunId, "all", 1, 1);
        var oneQueries = probe.Commands.Count;
        probe.Start();
        var many = await service.GetRunTeamsAsync(catalog.RunId, "all", 1, 25);
        Check(one is { Total: 60, Items.Count: 1 } && many is { Total: 60, Items.Count: 25 }
            && probe.Commands.Count == oneQueries && oneQueries <= 5
            && JsonSerializer.Serialize(one.Items[0]) == JsonSerializer.Serialize(many.Items[0]),
            "Run-team pagination performs per-row reads or changes metadata across page sizes.");
        Check(many!.Items.Any(item => item.Team is { PlayerCount: 2, LastAttempt.Status: DepthChartTargetStatuses.AlreadySaved })
            && many.Items.Any(item => item.Team is { HasChart: true, PlayerCount: 0 }),
            "Run-team batch lost distinct-player counts, latest attempts, or published empty charts.");
        probe.Start();
        Check((await service.GetRunSummariesAsync(999, 25)) is { Total: 6, Items.Count: 0 }
            && probe.Commands.Count == 2, "Empty run page reads unnecessary details or loses total.");
        probe.Stop();

        var boxRun = await db.ScrapeRuns.Where(run => run.JobType == ScrapeJobTypes.BoxScores).Select(run => run.RunId).SingleAsync();
        Check(await service.GetRunStatusAsync(boxRun) is null && await service.GetRunStatusAsync(long.MaxValue) is null,
            "Status endpoint exposes a different job type or invents a missing run.");
        await RejectAsync(() => service.GetRunSummariesAsync(0, 25));
        await RejectAsync(() => service.GetRunSummariesAsync(1, 101));

        // Exercise discovery-in-progress separately from the completed historical fixture.
        var seasonId = await db.Seasons.Where(season => season.EndYear == 1978).Select(season => season.SeasonId).SingleAsync();
        var running = new ScrapeRun { JobType = ScrapeJobTypes.DepthCharts, Mode = ScrapeRunModes.Manual,
            ParserVersion = "read-fixture", Status = ScrapeRunStatuses.Running };
        db.Add(running); await db.SaveChangesAsync();
        db.Add(new ScrapeRunSeason { RunId = running.RunId, SeasonId = seasonId,
            ParserVersion = "read-fixture", DiscoveryStatus = SeasonDiscoveryStatuses.Processing });
        await db.SaveChangesAsync();
        var discovering = await service.GetRunStatusAsync(running.RunId);
        Check(discovering?.Progress is { Stage: "discovery", TotalTargets: null, CurrentSeasonEndYear: 1978,
            KnownTargets: 0, CanCancel: true, ExecutionState: "running" }, "Pending discovery lost indeterminate progress.");
        await db.ScrapeRunSeasons.Where(item => item.RunId == running.RunId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.DiscoveryStatus, SeasonDiscoveryStatuses.Failed));
        var failedDiscovery = await service.GetRunStatusAsync(running.RunId);
        Check(failedDiscovery?.Progress is { Stage: "charts", TotalTargets: 0, FailedDiscoverySeasons: 1 },
            "Completed discovery did not switch to a determinate target count.");
        Console.WriteLine("Depth read verification passed: bounded history/status/coverage/team queries, SQL aggregates, no evidence in polling, compatible details and chronological pagination.");
    }

    internal sealed class Probe : DbCommandInterceptor, IMaterializationInterceptor
    {
        private bool enabled;
        public List<string> Commands { get; } = [];
        public int MaterializedTargets { get; private set; }
        public void Start() { enabled = true; Commands.Clear(); MaterializedTargets = 0; }
        public void Stop() => enabled = false;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (enabled) Commands.Add(command.CommandText);
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }
        public object InitializedInstance(MaterializationInterceptionData data, object entity)
        {
            if (enabled && entity is ScrapeRunTeamSeason) MaterializedTargets++;
            return entity;
        }
    }
    private static async Task RejectAsync(Func<Task> operation)
    {
        try { await operation(); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException("Invalid summary pagination was accepted.");
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class DepthChartPersistenceVerification
{
    public static async Task RunAsync(string connectionString)
    {
        if (new NpgsqlConnectionStringBuilder(connectionString).Database?.StartsWith("nba_scrape_workflow_test_") != true)
            throw new InvalidOperationException("Depth-chart persistence verification requires an isolated database.");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["ConnectionStrings:NbaBetMotor"] = connectionString }).Build();
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        registrations.AddInfrastructure(configuration);
        await using var provider = registrations.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NbaDbContext>();
        var runs = scope.ServiceProvider.GetRequiredService<IScrapeRunRepository>();
        // Repositories and EF must share this transaction; no fixture survives the verification.
        await using var transaction = await db.Database.BeginTransactionAsync();
        var season = new Season { StartYear = 1975, EndYear = 1976, Label = "depth persistence fixture" };
        var firstFranchise = new Franchise { Name = "Depth fixture one" };
        var secondFranchise = new Franchise { Name = "Depth fixture two" };
        var player = new Player { BrefPlayerId = "depthfixture01", FullName = "Depth fixture player" };
        db.AddRange(season, firstFranchise, secondFranchise, player);
        await db.SaveChangesAsync();
        var firstTeam = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = firstFranchise.FranchiseId,
            BrefCode = "DPA", Name = "Depth fixture one" };
        var secondTeam = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = secondFranchise.FranchiseId,
            BrefCode = "DPB", Name = "Depth fixture two" };
        db.AddRange(firstTeam, secondTeam);
        await db.SaveChangesAsync();
        var boxRun = await runs.AddAsync(new ScrapeRun { Mode = "manual", ParserVersion = "depth-persistence-fixture" });
        var depthRun = await runs.AddAsync(new ScrapeRun { JobType = ScrapeJobTypes.DepthCharts, Mode = "manual", ParserVersion = "depth-persistence-fixture" });
        var retryRun = await runs.AddAsync(new ScrapeRun { JobType = ScrapeJobTypes.DepthCharts, Mode = "manual", ParserVersion = "depth-persistence-fixture", ParentRunId = depthRun.RunId });
        Check(boxRun.JobType == ScrapeJobTypes.BoxScores && depthRun.SeasonEndYear is null,
            "Run defaults or multi-season depth run persistence failed.");
        Check((await runs.GetRecentAsync(1000)).All(x => x.JobType == ScrapeJobTypes.BoxScores)
            && (await runs.GetRunningAsync()).All(x => x.JobType == ScrapeJobTypes.BoxScores),
            "Legacy run queries exposed depth-chart jobs.");
        Check((await runs.GetRecentByJobTypeAsync(ScrapeJobTypes.DepthCharts, 1000)).Any(x => x.RunId == depthRun.RunId)
            && (await runs.GetRunningByJobTypeAsync(ScrapeJobTypes.DepthCharts)).Any(x => x.RunId == depthRun.RunId)
            && (await runs.GetAllRunningAsync()).Any(x => x.RunId == boxRun.RunId)
            && (await runs.GetAllRunningAsync()).Any(x => x.RunId == depthRun.RunId),
            "Job-type queries or shared recovery omitted a job type.");
        depthRun.ErrorText = "Round-trip marker";
        await runs.UpdateAsync(depthRun);
        Check((await runs.GetByIdAsync(depthRun.RunId)) is { JobType: ScrapeJobTypes.DepthCharts, ErrorText: "Round-trip marker" },
            "Updating a depth run lost its job type.");

        var source = new SourceSnapshot { RunId = depthRun.RunId,
            Url = "https://www.basketball-reference.com/leagues/NBA_1976.html", HttpStatus = 200,
            ParserVersion = "depth-persistence-fixture", BodySha256 = new string('a', 64), RawHtmlPath = "fixture.html" };
        db.Add(source);
        await db.SaveChangesAsync();
        var firstVersion = new TeamDepthChartVersion { TeamSeasonId = firstTeam.TeamSeasonId,
            SourceSnapshotId = source.SnapshotId, ParserVersion = "depth-persistence-fixture", ContentSha256 = new string('b', 64) };
        var secondVersion = new TeamDepthChartVersion { TeamSeasonId = secondTeam.TeamSeasonId,
            SourceSnapshotId = source.SnapshotId, ParserVersion = "depth-persistence-fixture", ContentSha256 = new string('b', 64) };
        db.AddRange(firstVersion, secondVersion);
        await db.SaveChangesAsync();
        db.AddRange(
            new TeamDepthChartEntry { VersionId = firstVersion.VersionId, PositionCode = "PG", SourceOrder = 1,
                PlayerId = player.PlayerId, SourcePlayerName = player.FullName, PositionRaw = "Point Guard",
                MinutesPlayed = 1234.125m, PointsPerGame = 0m, ReboundsPerGame = null, AssistsPerGame = 5.625m,
                WinShares = -0.125m, SourceStatsRaw = "1234.125 MP, 0 Pts, 5.625 Ast, -0.125 WS" },
            new TeamDepthChartEntry { VersionId = firstVersion.VersionId, PositionCode = "SG", SourceOrder = 1,
                PlayerId = player.PlayerId, SourcePlayerName = player.FullName, PositionRaw = "Shooting Guard" },
            new TeamDepthChart { TeamSeasonId = firstTeam.TeamSeasonId, CurrentVersionId = firstVersion.VersionId,
                LastSuccessfulSnapshotId = source.SnapshotId },
            // All position groups may be empty for a new season; an empty successful version remains publishable.
            new TeamDepthChart { TeamSeasonId = secondTeam.TeamSeasonId, CurrentVersionId = secondVersion.VersionId,
                LastSuccessfulSnapshotId = source.SnapshotId },
            new ScrapeRunTeamSeason { RunId = depthRun.RunId, TeamSeasonId = firstTeam.TeamSeasonId,
                Status = DepthChartTargetStatuses.Succeeded, Attempts = 1, SourceSnapshotId = source.SnapshotId,
                ResultVersionId = firstVersion.VersionId },
            new ScrapeRunTeamSeason { RunId = depthRun.RunId, TeamSeasonId = secondTeam.TeamSeasonId },
            new ScrapeRunSeason { RunId = depthRun.RunId, SeasonId = season.SeasonId,
                DiscoveryStatus = SeasonDiscoveryStatuses.Succeeded, DiscoverySnapshotId = source.SnapshotId,
                ParserVersion = "depth-persistence-fixture", ValidatedTeamCount = 2, CatalogSha256 = new string('c', 64) });
        await db.SaveChangesAsync();
        db.Add(new ScrapeRunSeason { RunId = retryRun.RunId, SeasonId = season.SeasonId,
            DiscoveryStatus = SeasonDiscoveryStatuses.Reused, DiscoverySnapshotId = source.SnapshotId,
            ParserVersion = "depth-persistence-fixture", ValidatedTeamCount = 2, CatalogSha256 = new string('c', 64),
            CatalogSourceRunId = depthRun.RunId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var stored = await db.TeamDepthChartEntries.SingleAsync(x => x.VersionId == firstVersion.VersionId && x.PositionCode == "PG");
        Check(stored.MinutesPlayed == 1234.125m && stored.PointsPerGame == 0m && stored.ReboundsPerGame is null
            && stored.AssistsPerGame == 5.625m && stored.WinShares == -0.125m,
            "Depth statistics lost precision, signed WS, zero or null during persistence.");
        Check(await db.TeamDepthChartEntries.CountAsync(x => x.VersionId == firstVersion.VersionId && x.PlayerId == player.PlayerId) == 2
            && !await db.TeamDepthChartEntries.AnyAsync(x => x.VersionId == secondVersion.VersionId)
            && await db.TeamDepthCharts.AnyAsync(x => x.TeamSeasonId == secondTeam.TeamSeasonId),
            "Multi-position players or an empty published chart were rejected.");

        await RejectAsync(db, transaction, $"UPDATE nba.team_depth_charts SET current_version_id={secondVersion.VersionId} WHERE team_season_id={firstTeam.TeamSeasonId}", "23503");
        await RejectAsync(db, transaction, $"UPDATE nba.scrape_run_team_seasons SET result_version_id={secondVersion.VersionId} WHERE run_id={depthRun.RunId} AND team_season_id={firstTeam.TeamSeasonId}", "23503");
        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_versions(team_season_id,source_snapshot_id,parser_version,content_sha256,chart_kind) VALUES({firstTeam.TeamSeasonId},{source.SnapshotId},{firstVersion.ParserVersion},{firstVersion.ContentSha256},'season_summary')", "23505");
        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_entries(version_id,position_code,source_order,player_id,source_player_name,position_raw) VALUES({firstVersion.VersionId},'PG',2,{player.PlayerId},'duplicate','PG')", "23505");
        await RejectAsync(db, transaction, $"UPDATE nba.team_depth_chart_entries SET minutes_played=-1 WHERE version_id={firstVersion.VersionId} AND position_code='PG'", "23514");
        await RejectAsync(db, transaction, $"UPDATE nba.team_depth_chart_entries SET position_code='G' WHERE version_id={firstVersion.VersionId} AND position_code='PG'", "23514");
        await RejectAsync(db, transaction, $"UPDATE nba.team_depth_chart_entries SET source_order=0 WHERE version_id={firstVersion.VersionId} AND position_code='PG'", "23514");
        await RejectAsync(db, transaction, $"UPDATE nba.team_depth_charts SET current_version_id=NULL WHERE team_season_id={firstTeam.TeamSeasonId}", "23502");
        await RejectAsync(db, transaction, $"UPDATE nba.scrape_run_seasons SET discovery_snapshot_id=NULL WHERE run_id={depthRun.RunId} AND season_id={season.SeasonId}", "23514");
        await RejectAsync(db, transaction, $"UPDATE nba.scrape_run_seasons SET catalog_source_run_id={retryRun.RunId} WHERE run_id={retryRun.RunId} AND season_id={season.SeasonId}", "23514");
        await RejectAsync(db, transaction, $"UPDATE nba.scrape_run_seasons SET catalog_source_run_id={boxRun.RunId} WHERE run_id={retryRun.RunId} AND season_id={season.SeasonId}", "23503");
        await RejectAsync(db, transaction, $"UPDATE nba.scrape_run_team_seasons SET status='succeeded' WHERE run_id={depthRun.RunId} AND team_season_id={secondTeam.TeamSeasonId}", "23514");
        await RejectAsync(db, transaction, $"UPDATE nba.scrape_runs SET job_type='unknown' WHERE run_id={depthRun.RunId}", "23514");
        await RejectAsync(db, transaction, $"DELETE FROM nba.source_snapshots WHERE snapshot_id={source.SnapshotId}", "23503");

        // A failed publication must roll back its pointer together with its target result.
        await transaction.CreateSavepointAsync("atomic_publication");
        var rolledBackVersion = new TeamDepthChartVersion { TeamSeasonId = firstTeam.TeamSeasonId,
            SourceSnapshotId = source.SnapshotId, ParserVersion = "depth-persistence-fixture", ContentSha256 = new string('d', 64) };
        db.Add(rolledBackVersion);
        await db.SaveChangesAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE nba.team_depth_charts SET current_version_id={rolledBackVersion.VersionId}, updated_at=now() WHERE team_season_id={firstTeam.TeamSeasonId}");
        await db.Database.ExecuteSqlInterpolatedAsync($"UPDATE nba.scrape_run_team_seasons SET status='failed', error_code='fixture' WHERE run_id={depthRun.RunId} AND team_season_id={firstTeam.TeamSeasonId}");
        await transaction.RollbackToSavepointAsync("atomic_publication");
        db.ChangeTracker.Clear();
        Check((await db.ScrapeRunTeamSeasons.SingleAsync(x => x.RunId == depthRun.RunId && x.TeamSeasonId == firstTeam.TeamSeasonId)).Status == DepthChartTargetStatuses.Succeeded
            && (await db.TeamDepthCharts.SingleAsync(x => x.TeamSeasonId == firstTeam.TeamSeasonId)).CurrentVersionId == firstVersion.VersionId
            && !await db.TeamDepthChartVersions.AnyAsync(x => x.VersionId == rolledBackVersion.VersionId),
            "Publication state did not roll back atomically.");
        await transaction.RollbackAsync();
        Console.WriteLine("Depth-chart persistence verification passed: run-type isolation, complete catalog/reuse evidence, empty charts, signed/null/zero statistics, identity constraints, provenance and atomic rollback.");
    }

    private static async Task RejectAsync(NbaDbContext db, IDbContextTransaction transaction, FormattableString command, string sqlState)
    {
        await transaction.CreateSavepointAsync("expected_rejection");
        var rejected = false;
        try { await db.Database.ExecuteSqlInterpolatedAsync(command); }
        catch (PostgresException exception) when (exception.SqlState == sqlState) { rejected = true; }
        finally { await transaction.RollbackToSavepointAsync("expected_rejection"); }
        Check(rejected, $"Expected PostgreSQL constraint rejection {sqlState} was not observed.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

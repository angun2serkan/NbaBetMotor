using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NbaBetMotor.Domain.Constants;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

internal static class DepthChartLayoutPersistenceVerification
{
    public static async Task RunAsync(string connectionString)
    {
        if (new NpgsqlConnectionStringBuilder(connectionString).Database?.StartsWith("nba_scrape_workflow_test_") != true)
            throw new InvalidOperationException("Layout persistence verification requires an isolated database.");
        var options = new DbContextOptionsBuilder<NbaDbContext>().UseNpgsql(connectionString,
            postgres => postgres.MigrationsHistoryTable("__EFMigrationsHistory", "nba"))
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
        NbaDbContextOptions.AddDomainMappings(options);
        await using var db = new NbaDbContext(options.Options);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var season = new Season { StartYear = 1972, EndYear = 1973, Label = "Layout persistence fixture" };
        var franchises = new[] { new Franchise { Name = "Layout DB one" }, new Franchise { Name = "Layout DB two" } };
        var player = new Player { BrefPlayerId = "layoutdb01", FullName = "Layout card player" };
        var run = new ScrapeRun { JobType = ScrapeJobTypes.DepthCharts, Mode = ScrapeRunModes.Manual, ParserVersion = "layout-db-fixture" };
        db.Add(season); db.AddRange(franchises); db.AddRange(player, run);
        await db.SaveChangesAsync();
        var firstTeam = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = franchises[0].FranchiseId,
            BrefCode = "LDA", Name = franchises[0].Name };
        var secondTeam = new TeamSeason { SeasonId = season.SeasonId, FranchiseId = franchises[1].FranchiseId,
            BrefCode = "LDB", Name = franchises[1].Name };
        var snapshot = new SourceSnapshot { RunId = run.RunId, ParserVersion = run.ParserVersion,
            Url = "https://www.basketball-reference.com/layout-db-fixture" };
        db.AddRange(firstTeam, secondTeam, snapshot);
        await db.SaveChangesAsync();
        var firstVersion = new TeamDepthChartVersion { TeamSeasonId = firstTeam.TeamSeasonId, SourceSnapshotId = snapshot.SnapshotId,
            ParserVersion = run.ParserVersion, ContentSha256 = new string('a', 64) };
        var secondVersion = new TeamDepthChartVersion { TeamSeasonId = secondTeam.TeamSeasonId, SourceSnapshotId = snapshot.SnapshotId,
            ParserVersion = run.ParserVersion, ContentSha256 = new string('a', 64) };
        db.AddRange(firstVersion, secondVersion);
        await db.SaveChangesAsync();
        db.Add(new TeamDepthChartEntry { VersionId = firstVersion.VersionId, PositionCode = "PG", SourceOrder = 1,
            PlayerId = player.PlayerId, SourcePlayerName = player.FullName, PositionRaw = "Point Guard", PointsPerGame = 12.5m });
        var initial = new TeamDepthChartLayoutRevision { TeamSeasonId = firstTeam.TeamSeasonId, BaseSourceVersionId = firstVersion.VersionId };
        var otherTeamRevision = new TeamDepthChartLayoutRevision { TeamSeasonId = secondTeam.TeamSeasonId, BaseSourceVersionId = secondVersion.VersionId };
        db.AddRange(initial, otherTeamRevision);
        await db.SaveChangesAsync();
        var firstCard = Guid.Parse("69cc9738-b3b6-4df6-ac64-fb334a96ef01");
        var copiedCard = Guid.Parse("69cc9738-b3b6-4df6-ac64-fb334a96ef02");
        var otherPositionCard = Guid.Parse("69cc9738-b3b6-4df6-ac64-fb334a96ef03");
        db.AddRange(new TeamDepthChartLayoutEntry { RevisionId = initial.RevisionId, CardId = firstCard,
                PlayerId = player.PlayerId, PositionCode = "PG", DisplayOrder = 1 },
            new TeamDepthChartLayoutEntry { RevisionId = initial.RevisionId, CardId = copiedCard,
                PlayerId = player.PlayerId, PositionCode = "PG", DisplayOrder = 2 },
            new TeamDepthChartLayoutEntry { RevisionId = initial.RevisionId, CardId = otherPositionCard,
                PlayerId = player.PlayerId, PositionCode = "C", DisplayOrder = 1 },
            new TeamDepthChart { TeamSeasonId = firstTeam.TeamSeasonId, CurrentVersionId = firstVersion.VersionId,
                LastSuccessfulSnapshotId = snapshot.SnapshotId, CurrentLayoutRevisionId = initial.RevisionId },
            new TeamDepthChart { TeamSeasonId = secondTeam.TeamSeasonId, CurrentVersionId = secondVersion.VersionId,
                LastSuccessfulSnapshotId = snapshot.SnapshotId });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var initialCards = await db.TeamDepthChartLayoutEntries.Where(e => e.RevisionId == initial.RevisionId).ToArrayAsync();
        Check(initialCards.Length == 3 && initialCards.All(e => e.PlayerId == player.PlayerId)
            && initialCards.Count(e => e.PositionCode == "PG") == 2 && initialCards.Select(e => e.CardId).ToHashSet().SetEquals([firstCard, copiedCard, otherPositionCard]),
            "A UUID card, same-position duplicate player or cross-position duplicate player did not survive persistence.");
        Check((await db.TeamDepthCharts.SingleAsync(c => c.TeamSeasonId == secondTeam.TeamSeasonId)).CurrentLayoutRevisionId is null,
            "A source-only chart unexpectedly acquired a manual layout head.");

        // Copy/delete/move operations append a new layout; prior revisions and source statistics stay intact.
        var changed = new TeamDepthChartLayoutRevision { TeamSeasonId = firstTeam.TeamSeasonId,
            BaseSourceVersionId = firstVersion.VersionId, ParentRevisionId = initial.RevisionId };
        db.Add(changed); await db.SaveChangesAsync();
        db.AddRange(new TeamDepthChartLayoutEntry { RevisionId = changed.RevisionId, CardId = firstCard,
                PlayerId = player.PlayerId, PositionCode = "SG", DisplayOrder = 1 },
            new TeamDepthChartLayoutEntry { RevisionId = changed.RevisionId, CardId = otherPositionCard,
                PlayerId = player.PlayerId, PositionCode = "C", DisplayOrder = 1 });
        await db.SaveChangesAsync();
        await db.TeamDepthCharts.Where(c => c.TeamSeasonId == firstTeam.TeamSeasonId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.CurrentLayoutRevisionId, changed.RevisionId));
        Check(await db.TeamDepthChartLayoutEntries.CountAsync(e => e.RevisionId == initial.RevisionId) == 3
            && await db.TeamDepthChartLayoutEntries.CountAsync(e => e.RevisionId == changed.RevisionId) == 2
            && !await db.TeamDepthChartLayoutEntries.AnyAsync(e => e.RevisionId == changed.RevisionId && e.CardId == copiedCard)
            && (await db.TeamDepthChartEntries.SingleAsync(e => e.VersionId == firstVersion.VersionId)).PointsPerGame == 12.5m,
            "Deleting or moving a card altered revision history or source box statistics.");

        var emptyManual = new TeamDepthChartLayoutRevision { TeamSeasonId = firstTeam.TeamSeasonId,
            BaseSourceVersionId = firstVersion.VersionId, ParentRevisionId = changed.RevisionId };
        db.Add(emptyManual); await db.SaveChangesAsync();
        await db.TeamDepthCharts.Where(c => c.TeamSeasonId == firstTeam.TeamSeasonId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.CurrentLayoutRevisionId, emptyManual.RevisionId));
        Check(!await db.TeamDepthChartLayoutEntries.AnyAsync(e => e.RevisionId == emptyManual.RevisionId)
            && (await db.TeamDepthChartLayoutRevisions.SingleAsync(r => r.RevisionId == emptyManual.RevisionId)).Kind == DepthChartLayoutKinds.Manual,
            "Deleting every card was rejected or converted into a reset revision.");
        var reset = new TeamDepthChartLayoutRevision { TeamSeasonId = firstTeam.TeamSeasonId,
            BaseSourceVersionId = firstVersion.VersionId, ParentRevisionId = emptyManual.RevisionId, Kind = DepthChartLayoutKinds.Reset };
        db.Add(reset); await db.SaveChangesAsync();
        await db.TeamDepthCharts.Where(c => c.TeamSeasonId == firstTeam.TeamSeasonId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.CurrentLayoutRevisionId, reset.RevisionId));
        Check((await db.TeamDepthCharts.SingleAsync(c => c.TeamSeasonId == firstTeam.TeamSeasonId)).CurrentLayoutRevisionId == reset.RevisionId
            && !await db.TeamDepthChartLayoutEntries.AnyAsync(e => e.RevisionId == reset.RevisionId),
            "Reset cleared its revision concurrency token or required fake card rows.");
        var refreshedVersion = new TeamDepthChartVersion { TeamSeasonId = firstTeam.TeamSeasonId, SourceSnapshotId = snapshot.SnapshotId,
            ParserVersion = run.ParserVersion, ContentSha256 = new string('b', 64) };
        db.Add(refreshedVersion); await db.SaveChangesAsync();
        var current = await db.TeamDepthCharts.AsTracking().SingleAsync(c => c.TeamSeasonId == firstTeam.TeamSeasonId);
        current.CurrentVersionId = refreshedVersion.VersionId; current.LastSuccessfulSnapshotId = snapshot.SnapshotId;
        await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        Check((await db.TeamDepthCharts.SingleAsync(c => c.TeamSeasonId == firstTeam.TeamSeasonId)).CurrentLayoutRevisionId == reset.RevisionId,
            "Updating source-version properties lost the persisted layout head.");

        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_layout_revisions(team_season_id,base_source_version_id,kind) VALUES({firstTeam.TeamSeasonId},{secondVersion.VersionId},'manual')", "23503");
        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_layout_revisions(team_season_id,base_source_version_id,parent_revision_id,kind) VALUES({firstTeam.TeamSeasonId},{firstVersion.VersionId},{otherTeamRevision.RevisionId},'manual')", "23503");
        await RejectAsync(db, transaction, $"UPDATE nba.team_depth_charts SET current_layout_revision_id={initial.RevisionId} WHERE team_season_id={secondTeam.TeamSeasonId}", "23503");
        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_layout_entries(revision_id,card_id,player_id,position_code,display_order) VALUES({initial.RevisionId},{Guid.NewGuid()},{player.PlayerId},'PG',1)", "23505");
        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_layout_entries(revision_id,card_id,player_id,position_code,display_order) VALUES({initial.RevisionId},{firstCard},{player.PlayerId},'SF',1)", "23505");
        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_layout_entries(revision_id,card_id,player_id,position_code,display_order) VALUES({initial.RevisionId},{Guid.Empty},{player.PlayerId},'SF',1)", "23514");
        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_layout_entries(revision_id,card_id,player_id,position_code,display_order) VALUES({initial.RevisionId},{Guid.NewGuid()},{player.PlayerId},'SF',0)", "23514");
        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_layout_entries(revision_id,card_id,player_id,position_code,display_order) VALUES({initial.RevisionId},{Guid.NewGuid()},{player.PlayerId},'G',1)", "23514");
        await RejectAsync(db, transaction, $"INSERT INTO nba.team_depth_chart_layout_revisions(team_season_id,base_source_version_id,kind) VALUES({firstTeam.TeamSeasonId},{firstVersion.VersionId},'unknown')", "23514");
        await RejectAsync(db, transaction, $"UPDATE nba.team_depth_chart_layout_revisions SET parent_revision_id={initial.RevisionId} WHERE revision_id={initial.RevisionId}", "23514");
        await RejectAsync(db, transaction, $"DELETE FROM nba.team_depth_chart_versions WHERE version_id={firstVersion.VersionId}", "23503");
        await RejectAsync(db, transaction, $"DELETE FROM nba.team_depth_chart_layout_revisions WHERE revision_id={initial.RevisionId}", "23503");

        await transaction.CreateSavepointAsync("layout_publication");
        var abandoned = new TeamDepthChartLayoutRevision { TeamSeasonId = firstTeam.TeamSeasonId,
            BaseSourceVersionId = refreshedVersion.VersionId, ParentRevisionId = reset.RevisionId };
        db.Add(abandoned); await db.SaveChangesAsync();
        db.Add(new TeamDepthChartLayoutEntry { RevisionId = abandoned.RevisionId, CardId = Guid.NewGuid(),
            PlayerId = player.PlayerId, PositionCode = "SF", DisplayOrder = 1 });
        await db.SaveChangesAsync();
        await db.TeamDepthCharts.Where(c => c.TeamSeasonId == firstTeam.TeamSeasonId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(c => c.CurrentLayoutRevisionId, abandoned.RevisionId));
        await transaction.RollbackToSavepointAsync("layout_publication"); db.ChangeTracker.Clear();
        Check(!await db.TeamDepthChartLayoutRevisions.AnyAsync(r => r.RevisionId == abandoned.RevisionId)
            && !await db.TeamDepthChartLayoutEntries.AnyAsync(e => e.RevisionId == abandoned.RevisionId)
            && (await db.TeamDepthCharts.SingleAsync(c => c.TeamSeasonId == firstTeam.TeamSeasonId)).CurrentLayoutRevisionId == reset.RevisionId,
            "A failed layout publication retained a revision, card or changed head.");
        await transaction.RollbackAsync();
        Console.WriteLine("Depth-chart layout persistence verification passed: UUID cards, duplicate players, append-only copy/delete history, reset tokens, same-team FKs, source refresh and atomic head rollback.");
    }

    private static async Task RejectAsync(NbaDbContext db, IDbContextTransaction transaction, FormattableString sql, string sqlState)
    {
        await transaction.CreateSavepointAsync("expected_layout_rejection");
        var rejected = false;
        try { await db.Database.ExecuteSqlInterpolatedAsync(sql); }
        catch (PostgresException exception) when (exception.SqlState == sqlState) { rejected = true; }
        finally { await transaction.RollbackToSavepointAsync("expected_layout_rejection"); }
        Check(rejected, $"Expected PostgreSQL layout constraint rejection {sqlState} was not observed.");
    }
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Conventions;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.DataAccess;

public sealed class NbaDbContext(DbContextOptions<NbaDbContext> options) : DbContext(options)
{
    public DbSet<H2FoulRun> H2FoulRuns => Set<H2FoulRun>();
    public DbSet<H2PerformanceRun> H2PerformanceRuns => Set<H2PerformanceRun>();
    public DbSet<H2FoulSeason> H2FoulSeasons => Set<H2FoulSeason>();
    public DbSet<H2PerformanceGame> H2PerformanceGames => Set<H2PerformanceGame>();
    public DbSet<H2PerformanceSeason> H2PerformanceSeasons => Set<H2PerformanceSeason>();
    public DbSet<H2DeviationRun> H2DeviationRuns => Set<H2DeviationRun>();
    public DbSet<H2DeviationSeason> H2DeviationSeasons => Set<H2DeviationSeason>();
    public DbSet<H2TrendAnalysisRun> H2TrendAnalysisRuns => Set<H2TrendAnalysisRun>();
    public DbSet<H2TrendAnalysisSeason> H2TrendAnalysisSeasons => Set<H2TrendAnalysisSeason>();
    public DbSet<H2RoleAnalysisRun> H2RoleAnalysisRuns => Set<H2RoleAnalysisRun>();
    public DbSet<H2RoleAnalysisSeason> H2RoleAnalysisSeasons => Set<H2RoleAnalysisSeason>();
    public DbSet<H2RoleSeasonData> H2RoleSeasonData => Set<H2RoleSeasonData>();
    public DbSet<H2SnapshotRun> H2SnapshotRuns => Set<H2SnapshotRun>();
    public DbSet<H2SnapshotGame> H2SnapshotGames => Set<H2SnapshotGame>();
    public DbSet<H2SnapshotInput> H2SnapshotInputs => Set<H2SnapshotInput>();
    public DbSet<H2SnapshotTarget> H2SnapshotTargets => Set<H2SnapshotTarget>();
    public DbSet<H2MinutesTestDefinitionRecord> H2MinutesTestDefinitions => Set<H2MinutesTestDefinitionRecord>();
    public DbSet<H2MinutesReportRecord> H2MinutesReports => Set<H2MinutesReportRecord>();
    public DbSet<H2DataInventoryReportRecord> H2DataInventoryReports => Set<H2DataInventoryReportRecord>();
    public DbSet<DataReviewCase> DataReviewCases => Set<DataReviewCase>();
    public DbSet<DataReviewChange> DataReviewChanges => Set<DataReviewChange>();
    public DbSet<BoxScoreWarning> BoxScoreWarnings => Set<BoxScoreWarning>();
    public DbSet<Season> Seasons => Set<Season>();
    public DbSet<Franchise> Franchises => Set<Franchise>();
    public DbSet<TeamSeason> TeamSeasons => Set<TeamSeason>();
    public DbSet<Player> Players => Set<Player>();
    public DbSet<Venue> Venues => Set<Venue>();
    public DbSet<Game> Games => Set<Game>();
    public DbSet<HalftimeGame> HalftimeGames => Set<HalftimeGame>();
    public DbSet<HalftimeObservation> HalftimeObservations => Set<HalftimeObservation>();
    public DbSet<HalftimeTrackingState> HalftimeTrackingStates => Set<HalftimeTrackingState>();
    public DbSet<HalftimeTrackingEvent> HalftimeTrackingEvents => Set<HalftimeTrackingEvent>();
    public DbSet<BilyonerBrowserCapture> BilyonerBrowserCaptures => Set<BilyonerBrowserCapture>();
    public DbSet<BilyonerAutomationState> BilyonerAutomationStates => Set<BilyonerAutomationState>();
    public DbSet<BilyonerBrowserJob> BilyonerBrowserJobs => Set<BilyonerBrowserJob>();
    public DbSet<ManualHalftimeOddsObservation> ManualHalftimeOddsObservations => Set<ManualHalftimeOddsObservation>();
    public DbSet<ManualHalftimeOddsLine> ManualHalftimeOddsLines => Set<ManualHalftimeOddsLine>();
    public DbSet<GameTeam> GameTeams => Set<GameTeam>();
    public DbSet<GameScope> GameScopes => Set<GameScope>();
    public DbSet<GamePlayer> GamePlayers => Set<GamePlayer>();
    public DbSet<ScrapeRun> ScrapeRuns => Set<ScrapeRun>();
    public DbSet<SourceSnapshot> SourceSnapshots => Set<SourceSnapshot>();
    public DbSet<GameExternalId> GameExternalIds => Set<GameExternalId>();
    public DbSet<PlayerExternalId> PlayerExternalIds => Set<PlayerExternalId>();
    public DbSet<TeamSeasonExternalId> TeamSeasonExternalIds => Set<TeamSeasonExternalId>();
    public DbSet<BoxScoreSourceImport> BoxScoreSourceImports => Set<BoxScoreSourceImport>();
    public DbSet<ScrapeRunGame> ScrapeRunGames => Set<ScrapeRunGame>();
    public DbSet<ScrapeRunSeason> ScrapeRunSeasons => Set<ScrapeRunSeason>();
    public DbSet<ScrapeRunTeamSeason> ScrapeRunTeamSeasons => Set<ScrapeRunTeamSeason>();
    public DbSet<TeamDepthChart> TeamDepthCharts => Set<TeamDepthChart>();
    public DbSet<TeamDepthChartVersion> TeamDepthChartVersions => Set<TeamDepthChartVersion>();
    public DbSet<TeamDepthChartEntry> TeamDepthChartEntries => Set<TeamDepthChartEntry>();
    public DbSet<TeamDepthChartLayoutRevision> TeamDepthChartLayoutRevisions => Set<TeamDepthChartLayoutRevision>();
    public DbSet<TeamDepthChartLayoutEntry> TeamDepthChartLayoutEntries => Set<TeamDepthChartLayoutEntry>();
    public DbSet<TeamDepthChartReview> TeamDepthChartReviews => Set<TeamDepthChartReview>();
    public DbSet<TeamBoxScore> TeamBoxScores => Set<TeamBoxScore>();
    public DbSet<PlayerBoxScore> PlayerBoxScores => Set<PlayerBoxScore>();
    public DbSet<PlayerBoxScoreAdvanced> PlayerBoxScoreAdvanced => Set<PlayerBoxScoreAdvanced>();
    public DbSet<TeamBoxScoreAdvanced> TeamBoxScoreAdvanced => Set<TeamBoxScoreAdvanced>();
    public DbSet<LineScore> LineScores => Set<LineScore>();
    public DbSet<BoxScoreCoverage> BoxScoreCoverage => Set<BoxScoreCoverage>();

    public DbSet<CardProfileRecord> CardProfiles => Set<CardProfileRecord>();
    public DbSet<CardInputSnapshotRecord> CardInputSnapshots => Set<CardInputSnapshotRecord>();
    public DbSet<CardInputRowRecord> CardInputRows => Set<CardInputRowRecord>();
    public DbSet<PlayerSeasonCardRecord> PlayerSeasonCards => Set<PlayerSeasonCardRecord>();
    public DbSet<PlayerDailyStateRecord> PlayerDailyStates => Set<PlayerDailyStateRecord>();
    public DbSet<CardGenerationRunRecord> CardGenerationRuns => Set<CardGenerationRunRecord>();
    public DbSet<CardRunItemRecord> CardRunItems => Set<CardRunItemRecord>();
    public DbSet<CardPublicationRecord> CardPublications => Set<CardPublicationRecord>();
    public DbSet<CardPublicationItemRecord> CardPublicationItems => Set<CardPublicationItemRecord>();
    public DbSet<CardPublicationHeadRecord> CardPublicationHeads => Set<CardPublicationHeadRecord>();
    public DbSet<PlayerProfileCurvePointRecord> PlayerProfileCurvePoints => Set<PlayerProfileCurvePointRecord>();
    public DbSet<DailyCardJobRecord> DailyCardJobs => Set<DailyCardJobRecord>();
    public DbSet<DailyCardJobDayRecord> DailyCardJobDays => Set<DailyCardJobDayRecord>();
    public DbSet<AnnualCardJobRecord> AnnualCardJobs => Set<AnnualCardJobRecord>();
    public DbSet<HistoricalCardSourceRecord> HistoricalCardSources => Set<HistoricalCardSourceRecord>();
    public DbSet<HistoricalCardSourceGameRecord> HistoricalCardSourceGames => Set<HistoricalCardSourceGameRecord>();
    public DbSet<HistoricalPlayerDatasetRecord> HistoricalPlayerDatasets => Set<HistoricalPlayerDatasetRecord>();
    public DbSet<HistoricalDatasetDayRecord> HistoricalDatasetDays => Set<HistoricalDatasetDayRecord>();
    public DbSet<HistoricalPlayerDayRecord> HistoricalPlayerDays => Set<HistoricalPlayerDayRecord>();
    public DbSet<HistoricalDatasetJobRecord> HistoricalDatasetJobs => Set<HistoricalDatasetJobRecord>();
    public DbSet<HistoricalCleanupReceiptRecord> HistoricalCleanupReceipts => Set<HistoricalCleanupReceiptRecord>();
    public DbSet<HistoricalCleanupJobRecord> HistoricalCleanupJobs => Set<HistoricalCleanupJobRecord>();
    public DbSet<HistoricalPlayerWindowRecord> HistoricalPlayerWindows => Set<HistoricalPlayerWindowRecord>();
    public DbSet<HistoricalPlayerWindowHalfRecord> HistoricalPlayerWindowHalves => Set<HistoricalPlayerWindowHalfRecord>();

    public DbSet<BoxscoreValidationView> BoxscoreValidation => Set<BoxscoreValidationView>();
    public DbSet<GameSummaryView> GameSummary => Set<GameSummaryView>();
    public DbSet<PlayerGameBoxscoreView> PlayerGameBoxscore => Set<PlayerGameBoxscoreView>();
    public DbSet<PlayerPeriodBoxscoreView> PlayerPeriodBoxscore => Set<PlayerPeriodBoxscoreView>();
    public DbSet<PlayerSeasonPerGameView> PlayerSeasonPerGame => Set<PlayerSeasonPerGameView>();
    public DbSet<PlayerSeasonPeriodStatsView> PlayerSeasonPeriodStats => Set<PlayerSeasonPeriodStatsView>();
    public DbSet<PlayerSeasonTotalsView> PlayerSeasonTotals => Set<PlayerSeasonTotalsView>();
    public DbSet<PlayerTeamSeasonTotalsView> PlayerTeamSeasonTotals => Set<PlayerTeamSeasonTotalsView>();
    public DbSet<RegularSeasonGamesView> RegularSeasonGames => Set<RegularSeasonGamesView>();
    public DbSet<ScrapeGapsView> ScrapeGaps => Set<ScrapeGapsView>();
    public DbSet<TeamGameBoxscoreView> TeamGameBoxscore => Set<TeamGameBoxscoreView>();
    public DbSet<TeamPeriodBoxscoreView> TeamPeriodBoxscore => Set<TeamPeriodBoxscoreView>();
    public DbSet<TeamSeasonPeriodStatsView> TeamSeasonPeriodStats => Set<TeamSeasonPeriodStatsView>();
    public DbSet<TeamSeasonStatsView> TeamSeasonStats => Set<TeamSeasonStatsView>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Conventions.Remove(typeof(ForeignKeyIndexConvention));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("nba");
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(NbaDbContext).Assembly);
        modelBuilder.Entity<TeamBoxScore>().HasQueryFilter(x => !DataReviewCases.Any(r => r.GameId == x.GameId && r.IsCurrent && r.Status != "approved" && !r.KeepsApprovedData));
        modelBuilder.Entity<PlayerBoxScore>().HasQueryFilter(x => !DataReviewCases.Any(r => r.GameId == x.GameId && r.IsCurrent && r.Status != "approved" && !r.KeepsApprovedData));
        modelBuilder.Entity<TeamBoxScoreAdvanced>().HasQueryFilter(x => !DataReviewCases.Any(r => r.GameId == x.GameId && r.IsCurrent
            && ((r.Status != "approved" && !r.KeepsApprovedData) || r.DraftJson != "[]" || r.SourceSnapshotId != x.SourceSnapshotId
                || (r.KeepsApprovedData && DataReviewCases.Where(a => a.GameId == r.GameId && a.Status == "approved")
                    .OrderByDescending(a => a.ReviewId).Select(a => a.DraftJson).FirstOrDefault() != "[]"))));
        modelBuilder.Entity<PlayerBoxScoreAdvanced>().HasQueryFilter(x => !DataReviewCases.Any(r => r.GameId == x.GameId && r.IsCurrent
            && ((r.Status != "approved" && !r.KeepsApprovedData) || r.DraftJson != "[]" || r.SourceSnapshotId != x.SourceSnapshotId
                || (r.KeepsApprovedData && DataReviewCases.Where(a => a.GameId == r.GameId && a.Status == "approved")
                    .OrderByDescending(a => a.ReviewId).Select(a => a.DraftJson).FirstOrDefault() != "[]"))));
        modelBuilder.Entity<BoxScoreWarning>().HasQueryFilter(x => !DataReviewCases.Any(r => r.GameId == x.GameId && r.IsCurrent && r.Status != "approved" && !r.KeepsApprovedData));
    }
}

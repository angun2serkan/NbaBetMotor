using System;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Infrastructure.DataAccess;
using NbaBetMotor.Infrastructure.H2RoleAnalysis;
using NbaBetMotor.Infrastructure.H2TrendAnalysis;
using NbaBetMotor.Infrastructure.H2DeviationAnalysis;
using NbaBetMotor.Infrastructure.H2FoulAnalysis;
using NbaBetMotor.Infrastructure.H2PerformanceAnalysis;
using Npgsql;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Infrastructure.Scraping;
using NbaBetMotor.Infrastructure.Scraping.Parsing;
using System.Globalization;
using System.Net;
using NbaBetMotor.Application.DepthCharts;
using NbaBetMotor.Infrastructure.DepthCharts;
using NbaBetMotor.Application.Abstractions.Games;
using NbaBetMotor.Application.Halftime;
using NbaBetMotor.Application.Listing;
using NbaBetMotor.Infrastructure.Games;
using NbaBetMotor.Application.Scraping.Nba;
using NbaBetMotor.Infrastructure.Scraping.Nba;
using NbaBetMotor.Infrastructure.Nba;
using NbaBetMotor.Application.DepthCharts.Espn;
using NbaBetMotor.Infrastructure.Scraping.Espn;
using NbaBetMotor.Application.Teams;
using NbaBetMotor.Infrastructure.Teams;
using NbaBetMotor.Application.Players;
using NbaBetMotor.Infrastructure.Players;
using NbaBetMotor.Application.PlayerCards.Persistence;
using NbaBetMotor.Infrastructure.PlayerCards;

namespace NbaBetMotor.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("NbaBetMotor");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:NbaBetMotor must be configured in appsettings.json or environment variables.");
        }

        services.AddSingleton<NpgsqlDataSource>(_ =>
        {
            var settings = new NpgsqlConnectionStringBuilder(connectionString);
            if (string.IsNullOrWhiteSpace(settings.SearchPath))
            {
                settings.SearchPath = "nba, public";
            }

            if (string.IsNullOrWhiteSpace(settings.ApplicationName))
            {
                settings.ApplicationName = "NbaBetMotor.Api";
            }

            return NpgsqlDataSource.Create(settings.ConnectionString);
        });

        services.AddScoped<NbaBetMotor.Infrastructure.H2Comparison.ComparisonStore>();
        services.AddScoped<NbaBetMotor.Infrastructure.H2Research.H2ResearchStore>();
        services.AddScoped<NbaBetMotor.Infrastructure.H2Allocation.H2AllocationStore>();
        services.AddScoped<NbaBetMotor.Infrastructure.H2Ablation.H2AblationStore>();
        services.AddScoped<NbaBetMotor.Infrastructure.H2Tuning.H2TuningStore>();
        services.AddScoped<NbaBetMotor.Infrastructure.H2Usage.H2UsageStore>();
        services.AddScoped<NbaBetMotor.Infrastructure.H2Hurdle.H2HurdleStore>();
        services.AddSingleton<IDatabaseConnectionChecker, PostgresConnectionChecker>();
        services.AddDbContext<NbaDbContext>((provider, options) =>
            NbaDbContextOptions.Configure(options, provider.GetRequiredService<NpgsqlDataSource>()));
        services.AddScoped<PostgresSession>();
        services.AddScoped<IUnitOfWork>(provider => provider.GetRequiredService<PostgresSession>());
        services.AddScoped<ISeasonRepository, SeasonRepository>();
        services.AddScoped<IFranchiseRepository, FranchiseRepository>();
        services.AddScoped<ITeamSeasonRepository, TeamSeasonRepository>();
        services.AddScoped<IPlayerRepository, PlayerRepository>();
        services.AddScoped<IVenueRepository, VenueRepository>();
        services.AddScoped<IGameRepository, GameRepository>();
        services.AddScoped<IHalftimeOddsService, HalftimeOddsService>();
        services.AddScoped<IHalftimeTrackingStore, HalftimeTrackingStore>();
        services.AddScoped<IHalftimeScheduleStore, HalftimeScheduleStore>();
        services.AddSingleton<INbaHalftimeScheduleSource, NbaHalftimeScheduleSource>();
        services.AddSingleton<HalftimeScheduleHealth>();
        services.AddScoped<IBilyonerBrowserCaptureStore, BilyonerBrowserCaptureStore>();
        services.AddScoped<IBilyonerAutomationStore, BilyonerAutomationStore>();
        services.AddSingleton<INbaHalftimeLiveSource, NbaHalftimeLiveSource>();
        services.AddScoped<IBoxScoreListQueryService, BoxScoreListQueryService>();
        services.AddScoped<ITeamQueryService, TeamQueryService>();
        services.AddScoped<ITeamGameQueryService, TeamGameQueryService>();
        services.AddScoped<IPlayerQueryService, PlayerQueryService>();
        services.AddScoped<NbaBetMotor.Application.Models.IH2MinutesStudyService, NbaBetMotor.Infrastructure.Models.H2MinutesStudyService>();
        services.AddScoped<NbaBetMotor.Application.Models.IH2DataInventoryService, NbaBetMotor.Infrastructure.Models.H2DataInventoryService>();
        services.AddScoped<NbaBetMotor.Application.Models.IH2SnapshotService, NbaBetMotor.Infrastructure.H2MinutesSnapshots.H2SnapshotService>();
        services.AddScoped<NbaBetMotor.Infrastructure.H2MinutesSnapshots.R03SnapshotBuilder>();
        services.AddSingleton<H2TrendArchive>();
        services.AddScoped<H2FoulAnalysisBuilder>();
        services.AddScoped<H2PerformanceAnalysisBuilder>();
        services.AddScoped<NbaBetMotor.Application.Models.IH2FoulAnalysisService, H2FoulAnalysisService>();
        services.AddScoped<NbaBetMotor.Application.Models.IH2PerformanceAnalysisService, H2PerformanceAnalysisService>();
        services.AddScoped<H2DeviationAnalysisBuilder>();
        services.AddScoped<NbaBetMotor.Application.Models.IH2DeviationAnalysisService, H2DeviationAnalysisService>();
        services.AddScoped<H2TrendAnalysisBuilder>();
        services.AddScoped<NbaBetMotor.Application.Models.IH2TrendAnalysisService, H2TrendAnalysisService>();
        services.AddSingleton<H2RoleArchive>();
        services.AddScoped<H2RoleAnalysisBuilder>();
        services.AddScoped<NbaBetMotor.Application.Models.IH2RoleAnalysisService,H2RoleAnalysisService>();
        services.AddScoped<ICardInputReader, CardInputReader>();
        services.AddScoped<ICardPersistenceStore, CardPersistenceStore>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.IPlayerCardArchiveService, PlayerCardArchiveService>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalCardSourceService, HistoricalCardSourceService>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalCalculationInputReader, HistoricalCalculationInputReader>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalPlayerDatasetStore, HistoricalPlayerDatasetStore>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalDatasetQueue, HistoricalDatasetQueue>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalDatasetProductionQueue, HistoricalDatasetQueue>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalDatasetCleanupService, HistoricalDatasetCleanupService>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalCleanupProcessor, HistoricalDatasetCleanupService>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalDatasetJobProcessor, HistoricalDatasetJobProcessor>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalDatasetPublicationService, HistoricalPlayerDatasetStore>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalDatasetPublicationProcessor, HistoricalDatasetPublicationProcessor>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalModelReader, HistoricalModelReader>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Historical.IHistoricalReadQueryService, HistoricalReadQueryService>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.ISeasonCardGenerationLease,
            PostgresSeasonCardGenerationLease>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.ISeasonCardManifestBuilder,
            SeasonCardManifestBuilder>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.IDailyCardManifestBuilder, DailyCardManifestBuilder>();
        services.AddScoped<DailyCardManagementService>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.IDailyCardManagementService>(p => p.GetRequiredService<DailyCardManagementService>());
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.IDailyCardJobProcessor>(p => p.GetRequiredService<DailyCardManagementService>());
        services.AddScoped<AnnualCardManagementService>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.IAnnualCardManagementService>(p => p.GetRequiredService<AnnualCardManagementService>());
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.IAnnualCardJobProcessor>(p => p.GetRequiredService<AnnualCardManagementService>());
        services.AddScoped<IListFilterOptionsQueryService, ListFilterOptionsQueryService>();
        services.AddScoped<IGameTeamRepository, GameTeamRepository>();
        services.AddScoped<IGameScopeRepository, GameScopeRepository>();
        services.AddScoped<IGamePlayerRepository, GamePlayerRepository>();
        services.AddScoped<IScrapeRunRepository, ScrapeRunRepository>();
        services.AddScoped<IDepthChartService, DepthChartService>();
        services.AddScoped<IDepthChartLayoutService, DepthChartLayoutService>();
        services.AddScoped<IDepthChartReviewService, DepthChartReviewService>();
        services.AddScoped<IEspnIdentityService, EspnIdentityService>();
        services.AddScoped<IEspnDepthIdentityReviewService, EspnDepthIdentityReviewService>();
        services.AddScoped<IScrapeRunGameRepository, ScrapeRunGameRepository>();
        services.AddScoped<IGameCompletionRepository, GameCompletionRepository>();
        services.AddScoped<ISavedScheduleReader, SavedScheduleReader>();
        services.AddScoped<ISourceSnapshotRepository, SourceSnapshotRepository>();
        services.AddScoped<ITeamBoxScoreRepository, TeamBoxScoreRepository>();
        services.AddScoped<IPlayerBoxScoreRepository, PlayerBoxScoreRepository>();
        services.AddScoped<IPlayerBoxScoreAdvancedRepository, PlayerBoxScoreAdvancedRepository>();
        services.AddScoped<ITeamBoxScoreAdvancedRepository, TeamBoxScoreAdvancedRepository>();
        services.AddScoped<ILineScoreRepository, LineScoreRepository>();
        services.AddScoped<IBoxScoreCoverageRepository, BoxScoreCoverageRepository>();
        services.AddScoped<IDataReviewRepository, DataReviewRepository>();
        services.AddScoped<IBoxScoreWarningRepository, BoxScoreWarningRepository>();
        services.AddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton(provider => new ScrapingOptions
        {
            DelayMilliseconds = ReadScrapingInt(configuration, "DelayMilliseconds", 3100),
            RequestTimeoutSeconds = ReadScrapingInt(configuration, "RequestTimeoutSeconds", 30),
            MaxAttempts = ReadScrapingInt(configuration, "MaxAttempts", 3),
            RawHtmlDirectory = Path.GetFullPath(configuration["Scraping:RawHtmlDirectory"] ?? Path.Combine("data", "raw-html"))
        });
        services.AddSingleton<BasketballReferenceRequestLimiter>();
        services.AddSingleton(_ =>
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
            };
            var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("NbaBetMotorScraper/1.0");
            client.DefaultRequestHeaders.Accept.ParseAdd("text/html");
            return client;
        });
        services.AddSingleton<IBasketballReferenceClient, BasketballReferenceClient>();
        services.AddSingleton(provider => new NbaClientOptions
        {
            DelayMilliseconds = ReadScrapingInt(configuration, "DelayMilliseconds", 3100, "NbaScraping"),
            RequestTimeoutSeconds = ReadScrapingInt(configuration, "RequestTimeoutSeconds", 30, "NbaScraping"),
            MaxAttempts = ReadScrapingInt(configuration, "MaxAttempts", 3, "NbaScraping")
        });
        services.AddSingleton<NbaRequestLimiter>();
        services.AddSingleton<INbaClient>(provider =>
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
            };
            var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NbaBetMotorScraper/1.0");
            http.DefaultRequestHeaders.Accept.ParseAdd("text/html");
            return new NbaClient(http, provider.GetRequiredService<NbaRequestLimiter>(),
                provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<NbaClient>>());
        });
        services.AddSingleton<INbaPageParser, NbaPageParser>();
        services.AddSingleton(_ => new EspnClientOptions
        {
            DelayMilliseconds = ReadScrapingInt(configuration, "DelayMilliseconds", 3100, "EspnScraping"),
            RequestTimeoutSeconds = ReadScrapingInt(configuration, "RequestTimeoutSeconds", 30, "EspnScraping"),
            MaxAttempts = ReadScrapingInt(configuration, "MaxAttempts", 3, "EspnScraping")
        });
        services.AddSingleton<EspnRequestLimiter>();
        services.AddSingleton<IEspnClient>(provider =>
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
            };
            var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("NbaBetMotorScraper/1.0");
            http.DefaultRequestHeaders.Accept.ParseAdd("text/html");
            return new EspnClient(http, provider.GetRequiredService<EspnRequestLimiter>(),
                provider.GetRequiredService<TimeProvider>(), provider.GetRequiredService<Microsoft.Extensions.Logging.ILogger<EspnClient>>());
        });
        services.AddSingleton<IEspnDepthChartParser, EspnDepthChartParser>();
        services.AddScoped<IBrefGameIdentityResolver, BrefGameIdentityResolver>();
        services.AddScoped<INbaSourceImportService, NbaSourceImportService>();
        services.AddSingleton<IRawHtmlStore, FileRawHtmlStore>();
        services.AddScoped<IGameImportWriter, GameImportWriter>();
        services.AddSingleton<IScheduleHtmlParser, ScheduleHtmlParser>();
        services.AddSingleton<IBoxScoreHtmlParser, BoxScoreHtmlParser>();
        services.AddSingleton<IPlayerProfileHtmlParser, PlayerProfileHtmlParser>();
        services.AddSingleton<ITeamCatalogHtmlParser, TeamCatalogHtmlParser>();
        services.AddSingleton<IDepthChartHtmlParser, DepthChartHtmlParser>();
        return services;
    }

    private static int ReadScrapingInt(IConfiguration configuration, string key, int fallback, string section = "Scraping")
    {
        var value = configuration[$"{section}:{key}"];
        if (value is null) return fallback;
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed : throw new InvalidOperationException($"{section}:{key} must be an integer.");
    }
}

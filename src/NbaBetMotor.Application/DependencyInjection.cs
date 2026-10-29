using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Abstractions.Games;
using NbaBetMotor.Application.Games;
using NbaBetMotor.Application.Scraping;
using NbaBetMotor.Application.Scraping.Nba;

namespace NbaBetMotor.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<NbaBetMotor.Application.Reviews.IDataReviewService, NbaBetMotor.Application.Reviews.DataReviewService>();
        services.AddScoped<NbaBetMotor.Application.Reviews.IReviewImportPolicy, NbaBetMotor.Application.Reviews.ReviewImportPolicy>();
        services.AddScoped<IScrapeRunService, ScrapeRunService>();
        services.AddScoped<IScrapeTrackingService, ScrapeTrackingService>();
        services.AddScoped<ISourceDocumentService, SourceDocumentService>();
        services.AddScoped<IScheduleGameService, ScheduleGameService>();
        services.AddScoped<IGameImportService, GameImportService>();
        services.AddScoped<IScrapeWorkflow, ScrapeWorkflow>();
        services.AddScoped<INbaScrapeWorkflow, NbaScrapeWorkflow>();
        services.AddScoped<IGameQueryService, GameQueryService>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.ISeasonCardGenerationService,
            NbaBetMotor.Application.PlayerCards.Generation.SeasonCardGenerationService>();
        services.AddScoped<NbaBetMotor.Application.PlayerCards.Generation.IDailyStateGenerationService,
            NbaBetMotor.Application.PlayerCards.Generation.DailyStateGenerationService>();
        return services;
    }
}

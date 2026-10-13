using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Abstractions.Scraping;
using NbaBetMotor.Application.Scraping;

namespace NbaBetMotor.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IScrapeRunService, ScrapeRunService>();
        services.AddScoped<ISourceDocumentService, SourceDocumentService>();
        services.AddScoped<IScheduleGameService, ScheduleGameService>();
        services.AddScoped<IGameImportService, GameImportService>();
        return services;
    }
}

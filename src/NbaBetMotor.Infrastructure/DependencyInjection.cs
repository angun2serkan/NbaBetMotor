using System;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NbaBetMotor.Application.Abstractions.DataAccess;
using NbaBetMotor.Infrastructure.DataAccess;
using Npgsql;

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

        services.AddSingleton<IDatabaseConnectionChecker, PostgresConnectionChecker>();
        return services;
    }
}

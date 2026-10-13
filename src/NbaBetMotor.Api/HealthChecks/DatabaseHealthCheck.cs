using Microsoft.Extensions.Diagnostics.HealthChecks;
using NbaBetMotor.Application.Abstractions.DataAccess;

namespace NbaBetMotor.Api.HealthChecks;

public sealed class DatabaseHealthCheck(IDatabaseConnectionChecker connectionChecker) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var status = await connectionChecker.CheckAsync(cancellationToken);
        if (!status.IsHealthy)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL connection or nba schema access failed.");
        }

        return HealthCheckResult.Healthy(
            "PostgreSQL connection and nba schema access verified.",
            new Dictionary<string, object>
            {
                ["database"] = status.Database ?? string.Empty,
                ["schema"] = status.Schema ?? string.Empty
            });
    }
}


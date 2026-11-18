using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

[DbContext(typeof(NbaDbContext))]
[Migration("20261116200000_AddH2UsageAnalysis")]
public sealed class AddH2UsageAnalysis : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var assembly = typeof(AddH2UsageAnalysis).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".h2-minute-usage.sql"));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        migrationBuilder.Sql(reader.ReadToEnd());
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP VIEW ml.h2_published_usage_reports;
            DROP TABLE ml.h2_usage_forecasts,ml.h2_usage_sources,ml.h2_usage_windows,ml.h2_usage_rows,
              ml.h2_usage_reports,ml.h2_usage_runs;
            """);
}

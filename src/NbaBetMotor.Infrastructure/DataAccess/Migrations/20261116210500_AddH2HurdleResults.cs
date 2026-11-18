using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

[DbContext(typeof(NbaDbContext))]
[Migration("20261116210500_AddH2HurdleResults")]
public sealed class AddH2HurdleResults : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var assembly = typeof(AddH2HurdleResults).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".h2-minute-hurdle-results.sql"));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        migrationBuilder.Sql(reader.ReadToEnd());
    }

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        DROP VIEW ml.h2_published_hurdle_reports;
        DROP TABLE ml.h2_hurdle_reports,ml.h2_hurdle_calibration,ml.h2_hurdle_scenarios,
          ml.h2_hurdle_rows,ml.h2_hurdle_methods;
        ALTER TABLE ml.h2_hurdle_runs DROP CONSTRAINT h2_hurdle_runs_source_unique;
        """);
}

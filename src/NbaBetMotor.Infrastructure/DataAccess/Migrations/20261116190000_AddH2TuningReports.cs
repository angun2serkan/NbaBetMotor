using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

[DbContext(typeof(NbaDbContext))]
[Migration("20261116190000_AddH2TuningReports")]
public sealed class AddH2TuningReports : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var assembly = typeof(AddH2TuningReports).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".h2-minute-tuning.sql"));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        migrationBuilder.Sql(reader.ReadToEnd());
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP VIEW ml.h2_published_tuning_reports;
            DROP TABLE ml.h2_tuning_selections, ml.h2_tuning_slices, ml.h2_tuning_reports, ml.h2_tuning_days, ml.h2_tuning_runs;
            """);
}

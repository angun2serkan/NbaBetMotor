using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

[DbContext(typeof(NbaDbContext))]
[Migration("20261116170000_AddH2AblationReports")]
public sealed class AddH2AblationReports : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var assembly = typeof(AddH2AblationReports).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".h2-minute-ablation.sql"));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        migrationBuilder.Sql(reader.ReadToEnd());
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP VIEW ml.h2_published_ablation_reports;
            DROP TABLE ml.h2_ablation_slices, ml.h2_ablation_reports, ml.h2_ablation_days, ml.h2_ablation_runs;
            """);
}

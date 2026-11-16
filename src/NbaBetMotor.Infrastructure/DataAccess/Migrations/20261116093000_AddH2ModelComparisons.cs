using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

[DbContext(typeof(NbaDbContext))]
[Migration("20261116093000_AddH2ModelComparisons")]
public sealed class AddH2ModelComparisons : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var assembly = typeof(AddH2ModelComparisons).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".h2-model-comparisons.sql"));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        migrationBuilder.Sql(reader.ReadToEnd());
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE ml.h2_comparison_cells, ml.h2_comparison_reports, ml.h2_comparison_rows, ml.h2_comparison_days, ml.h2_comparison_runs;");
}

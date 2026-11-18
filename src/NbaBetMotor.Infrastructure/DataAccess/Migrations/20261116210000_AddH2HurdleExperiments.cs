using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

[DbContext(typeof(NbaDbContext))]
[Migration("20261116210000_AddH2HurdleExperiments")]
public sealed class AddH2HurdleExperiments : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var assembly = typeof(AddH2HurdleExperiments).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".h2-minute-hurdle.sql"));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        migrationBuilder.Sql(reader.ReadToEnd());
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE ml.h2_hurdle_days, ml.h2_hurdle_runs;");
}

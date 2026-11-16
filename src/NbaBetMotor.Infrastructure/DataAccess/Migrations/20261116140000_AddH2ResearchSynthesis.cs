using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

[DbContext(typeof(NbaDbContext))]
[Migration("20261116140000_AddH2ResearchSynthesis")]
public sealed class AddH2ResearchSynthesis : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var assembly = typeof(AddH2ResearchSynthesis).Assembly;
        var resource = assembly.GetManifestResourceNames().Single(n => n.EndsWith(".h2-research-synthesis.sql"));
        using var reader = new StreamReader(assembly.GetManifestResourceStream(resource)!);
        migrationBuilder.Sql(reader.ReadToEnd());
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
            DROP VIEW ml.h2_published_research_reports;
            DROP TABLE ml.h2_research_slices, ml.h2_research_reports;
            """);
}

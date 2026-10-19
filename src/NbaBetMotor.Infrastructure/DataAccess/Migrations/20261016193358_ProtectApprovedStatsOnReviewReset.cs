using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

public partial class ProtectApprovedStatsOnReviewReset : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(ReadSql("ResetAwareReviewViews.sql"));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql(ReadSql("ReviewAwareViews.sql"));

    private static string ReadSql(string name)
    {
        using var stream = typeof(ProtectApprovedStatsOnReviewReset).Assembly.GetManifestResourceStream(
            "NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql." + name)
            ?? throw new InvalidOperationException("Missing migration resource: " + name);
        using var reader = new System.IO.StreamReader(stream);
        return reader.ReadToEnd();
    }
}

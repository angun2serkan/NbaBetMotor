using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddDepthChartReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "team_depth_chart_reviews",
                schema: "nba",
                columns: table => new
                {
                    review_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    team_season_id = table.Column<long>(type: "bigint", nullable: false),
                    source_version_id = table.Column<long>(type: "bigint", nullable: false),
                    layout_revision_id = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    notes = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("team_depth_chart_reviews_pkey", x => x.review_id);
                    table.CheckConstraint("team_depth_chart_reviews_notes_check", "notes IS NULL OR length(notes) <= 2000");
                    table.CheckConstraint("team_depth_chart_reviews_status_check", "status IN ('pending','needs_changes','reviewed')");
                    table.ForeignKey(
                        name: "team_depth_chart_reviews_layout_fkey",
                        columns: x => new { x.team_season_id, x.layout_revision_id },
                        principalSchema: "nba",
                        principalTable: "team_depth_chart_layout_revisions",
                        principalColumns: new[] { "team_season_id", "revision_id" });
                    table.ForeignKey(
                        name: "team_depth_chart_reviews_source_fkey",
                        columns: x => new { x.team_season_id, x.source_version_id },
                        principalSchema: "nba",
                        principalTable: "team_depth_chart_versions",
                        principalColumns: new[] { "team_season_id", "version_id" });
                    table.ForeignKey(
                        name: "team_depth_chart_reviews_team_fkey",
                        column: x => x.team_season_id,
                        principalSchema: "nba",
                        principalTable: "team_seasons",
                        principalColumn: "team_season_id");
                });

            migrationBuilder.CreateIndex(
                name: "team_depth_chart_reviews_team_latest_idx",
                schema: "nba",
                table: "team_depth_chart_reviews",
                columns: new[] { "team_season_id", "review_id" },
                descending: new[] { false, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "team_depth_chart_reviews",
                schema: "nba");
        }
    }
}

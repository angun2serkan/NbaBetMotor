using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddDepthChartLayouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "current_layout_revision_id",
                schema: "nba",
                table: "team_depth_charts",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "team_depth_chart_layout_revisions",
                schema: "nba",
                columns: table => new
                {
                    revision_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    team_season_id = table.Column<long>(type: "bigint", nullable: false),
                    base_source_version_id = table.Column<long>(type: "bigint", nullable: false),
                    parent_revision_id = table.Column<long>(type: "bigint", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("team_depth_chart_layout_revisions_pkey", x => x.revision_id);
                    table.UniqueConstraint("team_depth_chart_layout_revisions_team_revision_key", x => new { x.team_season_id, x.revision_id });
                    table.CheckConstraint("team_depth_chart_layout_revisions_kind_check", "kind IN ('manual','reset')");
                    table.CheckConstraint("team_depth_chart_layout_revisions_parent_check", "parent_revision_id IS NULL OR parent_revision_id <> revision_id");
                    table.ForeignKey(
                        name: "team_depth_chart_layout_revisions_base_version_fkey",
                        columns: x => new { x.team_season_id, x.base_source_version_id },
                        principalSchema: "nba",
                        principalTable: "team_depth_chart_versions",
                        principalColumns: new[] { "team_season_id", "version_id" });
                    table.ForeignKey(
                        name: "team_depth_chart_layout_revisions_parent_fkey",
                        columns: x => new { x.team_season_id, x.parent_revision_id },
                        principalSchema: "nba",
                        principalTable: "team_depth_chart_layout_revisions",
                        principalColumns: new[] { "team_season_id", "revision_id" });
                    table.ForeignKey(
                        name: "team_depth_chart_layout_revisions_team_season_fkey",
                        column: x => x.team_season_id,
                        principalSchema: "nba",
                        principalTable: "team_seasons",
                        principalColumn: "team_season_id");
                });

            migrationBuilder.CreateTable(
                name: "team_depth_chart_layout_entries",
                schema: "nba",
                columns: table => new
                {
                    revision_id = table.Column<long>(type: "bigint", nullable: false),
                    card_id = table.Column<Guid>(type: "uuid", nullable: false),
                    player_id = table.Column<long>(type: "bigint", nullable: false),
                    position_code = table.Column<string>(type: "text", nullable: false),
                    display_order = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("team_depth_chart_layout_entries_pkey", x => new { x.revision_id, x.card_id });
                    table.CheckConstraint("team_depth_chart_layout_entries_card_check", "card_id <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("team_depth_chart_layout_entries_order_check", "display_order > 0");
                    table.CheckConstraint("team_depth_chart_layout_entries_position_check", "position_code IN ('PG','SG','SF','PF','C')");
                    table.ForeignKey(
                        name: "team_depth_chart_layout_entries_player_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id");
                    table.ForeignKey(
                        name: "team_depth_chart_layout_entries_revision_fkey",
                        column: x => x.revision_id,
                        principalSchema: "nba",
                        principalTable: "team_depth_chart_layout_revisions",
                        principalColumn: "revision_id");
                });

            migrationBuilder.CreateIndex(
                name: "team_depth_chart_layout_entries_position_order_key",
                schema: "nba",
                table: "team_depth_chart_layout_entries",
                columns: new[] { "revision_id", "position_code", "display_order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "team_depth_chart_layout_revisions_team_time_idx",
                schema: "nba",
                table: "team_depth_chart_layout_revisions",
                columns: new[] { "team_season_id", "created_at", "revision_id" },
                descending: new[] { false, true, true });

            migrationBuilder.AddForeignKey(
                name: "team_depth_charts_current_layout_revision_fkey",
                schema: "nba",
                table: "team_depth_charts",
                columns: new[] { "team_season_id", "current_layout_revision_id" },
                principalSchema: "nba",
                principalTable: "team_depth_chart_layout_revisions",
                principalColumns: new[] { "team_season_id", "revision_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM nba.team_depth_chart_layout_revisions)
                       OR EXISTS (SELECT 1 FROM nba.team_depth_chart_layout_entries) THEN
                        RAISE EXCEPTION 'Manual depth-chart layout history must be preserved; downgrade refused.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropForeignKey(
                name: "team_depth_charts_current_layout_revision_fkey",
                schema: "nba",
                table: "team_depth_charts");

            migrationBuilder.DropTable(
                name: "team_depth_chart_layout_entries",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "team_depth_chart_layout_revisions",
                schema: "nba");

            migrationBuilder.DropColumn(
                name: "current_layout_revision_id",
                schema: "nba",
                table: "team_depth_charts");
        }
    }
}

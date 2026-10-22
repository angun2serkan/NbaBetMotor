using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddDepthCharts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "job_type",
                schema: "nba",
                table: "scrape_runs",
                type: "text",
                nullable: false,
                defaultValueSql: "'box_scores'::text");

            migrationBuilder.CreateTable(
                name: "scrape_run_seasons",
                schema: "nba",
                columns: table => new
                {
                    run_id = table.Column<long>(type: "bigint", nullable: false),
                    season_id = table.Column<long>(type: "bigint", nullable: false),
                    discovery_status = table.Column<string>(type: "text", nullable: false),
                    discovery_snapshot_id = table.Column<long>(type: "bigint", nullable: true),
                    parser_version = table.Column<string>(type: "text", nullable: false),
                    validated_team_count = table.Column<int>(type: "integer", nullable: true),
                    catalog_sha256 = table.Column<string>(type: "text", nullable: true),
                    catalog_source_run_id = table.Column<long>(type: "bigint", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    error_text = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("scrape_run_seasons_pkey", x => new { x.run_id, x.season_id });
                    table.CheckConstraint("scrape_run_seasons_count_check", "validated_team_count > 0");
                    table.CheckConstraint("scrape_run_seasons_evidence_check", "discovery_status NOT IN ('succeeded','reused') OR (discovery_snapshot_id IS NOT NULL AND validated_team_count IS NOT NULL AND catalog_sha256 IS NOT NULL)");
                    table.CheckConstraint("scrape_run_seasons_hash_check", "catalog_sha256 ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("scrape_run_seasons_reuse_check", "(discovery_status = 'reused') = (catalog_source_run_id IS NOT NULL) AND (catalog_source_run_id IS NULL OR catalog_source_run_id <> run_id)");
                    table.CheckConstraint("scrape_run_seasons_status_check", "discovery_status IN ('pending','processing','succeeded','reused','failed','interrupted','cancelled')");
                    table.CheckConstraint("scrape_run_seasons_time_check", "finished_at >= started_at");
                    table.ForeignKey(
                        name: "scrape_run_seasons_catalog_source_fkey",
                        columns: x => new { x.catalog_source_run_id, x.season_id },
                        principalSchema: "nba",
                        principalTable: "scrape_run_seasons",
                        principalColumns: new[] { "run_id", "season_id" });
                    table.ForeignKey(
                        name: "scrape_run_seasons_run_id_fkey",
                        column: x => x.run_id,
                        principalSchema: "nba",
                        principalTable: "scrape_runs",
                        principalColumn: "run_id");
                    table.ForeignKey(
                        name: "scrape_run_seasons_season_id_fkey",
                        column: x => x.season_id,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "season_id");
                    table.ForeignKey(
                        name: "scrape_run_seasons_snapshot_fkey",
                        column: x => x.discovery_snapshot_id,
                        principalSchema: "nba",
                        principalTable: "source_snapshots",
                        principalColumn: "snapshot_id");
                });

            migrationBuilder.CreateTable(
                name: "team_depth_chart_versions",
                schema: "nba",
                columns: table => new
                {
                    version_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    team_season_id = table.Column<long>(type: "bigint", nullable: false),
                    source_snapshot_id = table.Column<long>(type: "bigint", nullable: false),
                    parser_version = table.Column<string>(type: "text", nullable: false),
                    content_sha256 = table.Column<string>(type: "text", nullable: false),
                    chart_kind = table.Column<string>(type: "text", nullable: false),
                    warnings_json = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("team_depth_chart_versions_pkey", x => x.version_id);
                    table.UniqueConstraint("team_depth_chart_versions_team_version_key", x => new { x.team_season_id, x.version_id });
                    table.CheckConstraint("team_depth_chart_versions_hash_check", "content_sha256 ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("team_depth_chart_versions_kind_check", "chart_kind = 'season_summary'");
                    table.CheckConstraint("team_depth_chart_versions_warnings_check", "jsonb_typeof(warnings_json) = 'array'");
                    table.ForeignKey(
                        name: "team_depth_chart_versions_snapshot_fkey",
                        column: x => x.source_snapshot_id,
                        principalSchema: "nba",
                        principalTable: "source_snapshots",
                        principalColumn: "snapshot_id");
                    table.ForeignKey(
                        name: "team_depth_chart_versions_team_season_id_fkey",
                        column: x => x.team_season_id,
                        principalSchema: "nba",
                        principalTable: "team_seasons",
                        principalColumn: "team_season_id");
                });

            migrationBuilder.CreateTable(
                name: "scrape_run_team_seasons",
                schema: "nba",
                columns: table => new
                {
                    run_id = table.Column<long>(type: "bigint", nullable: false),
                    team_season_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    source_snapshot_id = table.Column<long>(type: "bigint", nullable: true),
                    result_version_id = table.Column<long>(type: "bigint", nullable: true),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    error_text = table.Column<string>(type: "text", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    finished_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("scrape_run_team_seasons_pkey", x => new { x.run_id, x.team_season_id });
                    table.CheckConstraint("scrape_run_team_seasons_attempts_check", "attempts >= 0");
                    table.CheckConstraint("scrape_run_team_seasons_result_check", "status NOT IN ('succeeded','unchanged','already_saved') OR result_version_id IS NOT NULL");
                    table.CheckConstraint("scrape_run_team_seasons_snapshot_check", "status NOT IN ('succeeded','unchanged') OR source_snapshot_id IS NOT NULL");
                    table.CheckConstraint("scrape_run_team_seasons_status_check", "status IN ('pending','processing','succeeded','unchanged','already_saved','source_unavailable','failed','interrupted','cancelled')");
                    table.CheckConstraint("scrape_run_team_seasons_time_check", "finished_at >= started_at");
                    table.ForeignKey(
                        name: "scrape_run_team_seasons_result_version_fkey",
                        columns: x => new { x.team_season_id, x.result_version_id },
                        principalSchema: "nba",
                        principalTable: "team_depth_chart_versions",
                        principalColumns: new[] { "team_season_id", "version_id" });
                    table.ForeignKey(
                        name: "scrape_run_team_seasons_run_id_fkey",
                        column: x => x.run_id,
                        principalSchema: "nba",
                        principalTable: "scrape_runs",
                        principalColumn: "run_id");
                    table.ForeignKey(
                        name: "scrape_run_team_seasons_snapshot_fkey",
                        column: x => x.source_snapshot_id,
                        principalSchema: "nba",
                        principalTable: "source_snapshots",
                        principalColumn: "snapshot_id");
                    table.ForeignKey(
                        name: "scrape_run_team_seasons_team_season_id_fkey",
                        column: x => x.team_season_id,
                        principalSchema: "nba",
                        principalTable: "team_seasons",
                        principalColumn: "team_season_id");
                });

            migrationBuilder.CreateTable(
                name: "team_depth_chart_entries",
                schema: "nba",
                columns: table => new
                {
                    version_id = table.Column<long>(type: "bigint", nullable: false),
                    position_code = table.Column<string>(type: "text", nullable: false),
                    source_order = table.Column<short>(type: "smallint", nullable: false),
                    player_id = table.Column<long>(type: "bigint", nullable: false),
                    source_player_name = table.Column<string>(type: "text", nullable: false),
                    position_raw = table.Column<string>(type: "text", nullable: false),
                    minutes_played = table.Column<decimal>(type: "numeric(12,3)", nullable: true),
                    points_per_game = table.Column<decimal>(type: "numeric(12,3)", nullable: true),
                    rebounds_per_game = table.Column<decimal>(type: "numeric(12,3)", nullable: true),
                    assists_per_game = table.Column<decimal>(type: "numeric(12,3)", nullable: true),
                    win_shares = table.Column<decimal>(type: "numeric(12,3)", nullable: true),
                    source_stats_raw = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("team_depth_chart_entries_pkey", x => new { x.version_id, x.position_code, x.source_order });
                    table.CheckConstraint("team_depth_chart_entries_order_check", "source_order > 0");
                    table.CheckConstraint("team_depth_chart_entries_position_check", "position_code IN ('PG','SG','SF','PF','C')");
                    table.CheckConstraint("team_depth_chart_entries_stats_check", "minutes_played >= 0 AND points_per_game >= 0 AND rebounds_per_game >= 0 AND assists_per_game >= 0");
                    table.ForeignKey(
                        name: "team_depth_chart_entries_player_id_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id");
                    table.ForeignKey(
                        name: "team_depth_chart_entries_version_id_fkey",
                        column: x => x.version_id,
                        principalSchema: "nba",
                        principalTable: "team_depth_chart_versions",
                        principalColumn: "version_id");
                });

            migrationBuilder.CreateTable(
                name: "team_depth_charts",
                schema: "nba",
                columns: table => new
                {
                    team_season_id = table.Column<long>(type: "bigint", nullable: false),
                    current_version_id = table.Column<long>(type: "bigint", nullable: false),
                    last_successful_snapshot_id = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("team_depth_charts_pkey", x => x.team_season_id);
                    table.CheckConstraint("team_depth_charts_time_check", "updated_at >= created_at");
                    table.ForeignKey(
                        name: "team_depth_charts_current_version_fkey",
                        columns: x => new { x.team_season_id, x.current_version_id },
                        principalSchema: "nba",
                        principalTable: "team_depth_chart_versions",
                        principalColumns: new[] { "team_season_id", "version_id" });
                    table.ForeignKey(
                        name: "team_depth_charts_last_snapshot_fkey",
                        column: x => x.last_successful_snapshot_id,
                        principalSchema: "nba",
                        principalTable: "source_snapshots",
                        principalColumn: "snapshot_id");
                    table.ForeignKey(
                        name: "team_depth_charts_team_season_id_fkey",
                        column: x => x.team_season_id,
                        principalSchema: "nba",
                        principalTable: "team_seasons",
                        principalColumn: "team_season_id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "scrape_runs_job_type_check",
                schema: "nba",
                table: "scrape_runs",
                sql: "job_type IN ('box_scores','depth_charts')");

            migrationBuilder.CreateIndex(
                name: "scrape_run_seasons_season_time_idx",
                schema: "nba",
                table: "scrape_run_seasons",
                columns: new[] { "season_id", "finished_at", "run_id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "scrape_run_seasons_status_idx",
                schema: "nba",
                table: "scrape_run_seasons",
                columns: new[] { "run_id", "discovery_status", "season_id" });

            migrationBuilder.CreateIndex(
                name: "scrape_run_team_seasons_status_idx",
                schema: "nba",
                table: "scrape_run_team_seasons",
                columns: new[] { "run_id", "status", "team_season_id" });

            migrationBuilder.CreateIndex(
                name: "scrape_run_team_seasons_team_time_idx",
                schema: "nba",
                table: "scrape_run_team_seasons",
                columns: new[] { "team_season_id", "finished_at", "run_id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "team_depth_chart_entries_player_idx",
                schema: "nba",
                table: "team_depth_chart_entries",
                columns: new[] { "player_id", "version_id" });

            migrationBuilder.CreateIndex(
                name: "team_depth_chart_entries_position_player_key",
                schema: "nba",
                table: "team_depth_chart_entries",
                columns: new[] { "version_id", "position_code", "player_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "team_depth_chart_versions_content_key",
                schema: "nba",
                table: "team_depth_chart_versions",
                columns: new[] { "team_season_id", "parser_version", "content_sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "team_depth_chart_versions_team_time_idx",
                schema: "nba",
                table: "team_depth_chart_versions",
                columns: new[] { "team_season_id", "created_at", "version_id" },
                descending: new[] { false, true, true });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM nba.scrape_runs WHERE job_type = 'depth_charts')
                       OR EXISTS (SELECT 1 FROM nba.scrape_run_seasons)
                       OR EXISTS (SELECT 1 FROM nba.scrape_run_team_seasons)
                       OR EXISTS (SELECT 1 FROM nba.team_depth_chart_versions) THEN
                        RAISE EXCEPTION 'Depth-chart data and run history must be preserved; downgrade refused.';
                    END IF;
                END $$;
                """);
            migrationBuilder.DropTable(
                name: "scrape_run_seasons",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "scrape_run_team_seasons",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "team_depth_chart_entries",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "team_depth_charts",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "team_depth_chart_versions",
                schema: "nba");

            migrationBuilder.DropCheckConstraint(
                name: "scrape_runs_job_type_check",
                schema: "nba",
                table: "scrape_runs");

            migrationBuilder.DropColumn(
                name: "job_type",
                schema: "nba",
                table: "scrape_runs");
        }
    }
}

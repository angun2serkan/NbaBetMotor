using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddH2RoleAnalyses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "h2_role_analysis_runs",
                schema: "ml",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    tolerance_seconds = table.Column<int>(type: "integer", nullable: false),
                    min_games = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true),
                    report_json = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_role_analysis_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_h2_role_analysis_runs_h2_snapshot_runs_source_run_id",
                        column: x => x.source_run_id,
                        principalSchema: "ml",
                        principalTable: "h2_snapshot_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "h2_role_season_data",
                schema: "ml",
                columns: table => new
                {
                    hash = table.Column<string>(type: "text", nullable: false),
                    source_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    season_end_year = table.Column<int>(type: "integer", nullable: false),
                    version = table.Column<string>(type: "text", nullable: false),
                    compressed_games = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_role_season_data", x => x.hash);
                    table.ForeignKey(
                        name: "FK_h2_role_season_data_h2_snapshot_runs_source_run_id",
                        column: x => x.source_run_id,
                        principalSchema: "ml",
                        principalTable: "h2_snapshot_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "h2_role_analysis_seasons",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    season_end_year = table.Column<int>(type: "integer", nullable: false),
                    data_hash = table.Column<string>(type: "text", nullable: false),
                    summary_json = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_role_analysis_seasons", x => new { x.run_id, x.season_end_year });
                    table.ForeignKey(
                        name: "FK_h2_role_analysis_seasons_h2_role_analysis_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "ml",
                        principalTable: "h2_role_analysis_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_h2_role_analysis_seasons_h2_role_season_data_data_hash",
                        column: x => x.data_hash,
                        principalSchema: "ml",
                        principalTable: "h2_role_season_data",
                        principalColumn: "hash",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_h2_role_analysis_runs_idempotency_key",
                schema: "ml",
                table: "h2_role_analysis_runs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_h2_role_analysis_runs_status_created_at",
                schema: "ml",
                table: "h2_role_analysis_runs",
                columns: new[] { "status", "created_at" });

            migrationBuilder.CreateIndex(
                name: "IX_h2_role_season_data_source_run_id_season_end_year_version",
                schema: "ml",
                table: "h2_role_season_data",
                columns: new[] { "source_run_id", "season_end_year", "version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "h2_role_analysis_seasons",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "h2_role_analysis_runs",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "h2_role_season_data",
                schema: "ml");
        }
    }
}

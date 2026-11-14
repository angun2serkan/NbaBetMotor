using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddH2DeviationAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "h2_deviation_runs",
                schema: "ml",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    margin_report_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    margin_title = table.Column<string>(type: "text", nullable: false),
                    history_window = table.Column<int>(type: "integer", nullable: false),
                    min_games = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true),
                    report_json = table.Column<string>(type: "text", nullable: true),
                    margin_report_json = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_deviation_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_h2_deviation_runs_h2_trend_analysis_runs_source_run_id",
                        column: x => x.source_run_id,
                        principalSchema: "ml",
                        principalTable: "h2_trend_analysis_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "h2_deviation_seasons",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    season_end_year = table.Column<int>(type: "integer", nullable: false),
                    forecasts = table.Column<byte[]>(type: "bytea", nullable: false),
                    forecast_hash = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_deviation_seasons", x => new { x.run_id, x.season_end_year });
                    table.ForeignKey(
                        name: "FK_h2_deviation_seasons_h2_deviation_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "ml",
                        principalTable: "h2_deviation_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_h2_deviation_runs_idempotency_key",
                schema: "ml",
                table: "h2_deviation_runs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_h2_deviation_runs_margin_report_id",
                schema: "ml",
                table: "h2_deviation_runs",
                column: "margin_report_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_h2_deviation_runs_status_created_at",
                schema: "ml",
                table: "h2_deviation_runs",
                columns: new[] { "status", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "h2_deviation_seasons",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "h2_deviation_runs",
                schema: "ml");
        }
    }
}

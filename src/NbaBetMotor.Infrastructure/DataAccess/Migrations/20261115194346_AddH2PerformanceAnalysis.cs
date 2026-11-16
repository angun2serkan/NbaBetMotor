using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddH2PerformanceAnalysis : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "h2_performance_runs",
                schema: "ml",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    card_window = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error = table.Column<string>(type: "text", nullable: true),
                    report_json = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_performance_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_h2_performance_runs_h2_foul_runs_source_run_id",
                        column: x => x.source_run_id,
                        principalSchema: "ml",
                        principalTable: "h2_foul_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "h2_performance_seasons",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    season_end_year = table.Column<int>(type: "integer", nullable: false),
                    forecast_hash = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_performance_seasons", x => new { x.run_id, x.season_end_year });
                    table.ForeignKey(
                        name: "FK_h2_performance_seasons_h2_performance_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "ml",
                        principalTable: "h2_performance_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "h2_performance_games",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: false),
                    season_end_year = table.Column<int>(type: "integer", nullable: false),
                    game_date = table.Column<DateOnly>(type: "date", nullable: false),
                    forecasts = table.Column<byte[]>(type: "bytea", nullable: false),
                    forecast_hash = table.Column<string>(type: "text", nullable: false),
                    player_index = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_performance_games", x => new { x.run_id, x.game_id });
                    table.ForeignKey(
                        name: "FK_h2_performance_games_h2_performance_seasons_run_id_season_e~",
                        columns: x => new { x.run_id, x.season_end_year },
                        principalSchema: "ml",
                        principalTable: "h2_performance_seasons",
                        principalColumns: new[] { "run_id", "season_end_year" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_h2_performance_games_run_id_season_end_year_game_date",
                schema: "ml",
                table: "h2_performance_games",
                columns: new[] { "run_id", "season_end_year", "game_date" });

            migrationBuilder.CreateIndex(
                name: "IX_h2_performance_runs_idempotency_key",
                schema: "ml",
                table: "h2_performance_runs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_h2_performance_runs_status_created_at",
                schema: "ml",
                table: "h2_performance_runs",
                columns: new[] { "status", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "h2_performance_games",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "h2_performance_seasons",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "h2_performance_runs",
                schema: "ml");
        }
    }
}

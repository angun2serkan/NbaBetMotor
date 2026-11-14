using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddH2HalftimeSnapshots : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "h2_snapshot_inputs",
                schema: "ml",
                columns: table => new
                {
                    hash = table.Column<string>(type: "text", nullable: false),
                    payload = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_snapshot_inputs", x => x.hash);
                });

            migrationBuilder.CreateTable(
                name: "h2_snapshot_runs",
                schema: "ml",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    scope = table.Column<string>(type: "text", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: true),
                    title = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    total_games = table.Column<int>(type: "integer", nullable: false),
                    processed_games = table.Column<int>(type: "integer", nullable: false),
                    error = table.Column<string>(type: "text", nullable: true),
                    report_json = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_snapshot_runs", x => x.id);
                    table.CheckConstraint("h2_snapshot_scope", "(scope='single_game' AND game_id IS NOT NULL) OR (scope='four_seasons' AND game_id IS NULL)");
                    table.CheckConstraint("h2_snapshot_status", "status IN ('queued','running','completed','cancelled','failed')");
                });

            migrationBuilder.CreateTable(
                name: "h2_snapshot_targets",
                schema: "ml",
                columns: table => new
                {
                    hash = table.Column<string>(type: "text", nullable: false),
                    payload = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_snapshot_targets", x => x.hash);
                });

            migrationBuilder.CreateTable(
                name: "h2_snapshot_games",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: false),
                    season_end_year = table.Column<int>(type: "integer", nullable: false),
                    game_date = table.Column<DateOnly>(type: "date", nullable: false),
                    home_team = table.Column<string>(type: "text", nullable: true),
                    away_team = table.Column<string>(type: "text", nullable: true),
                    exclusion_reason = table.Column<string>(type: "text", nullable: true),
                    player_count = table.Column<int>(type: "integer", nullable: false),
                    zero_h1_count = table.Column<int>(type: "integer", nullable: false),
                    valid_target_count = table.Column<int>(type: "integer", nullable: false),
                    input_hash = table.Column<string>(type: "text", nullable: true),
                    target_hash = table.Column<string>(type: "text", nullable: true),
                    coverage_json = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_h2_snapshot_games", x => new { x.run_id, x.game_id });
                    table.ForeignKey(
                        name: "FK_h2_snapshot_games_h2_snapshot_inputs_input_hash",
                        column: x => x.input_hash,
                        principalSchema: "ml",
                        principalTable: "h2_snapshot_inputs",
                        principalColumn: "hash");
                    table.ForeignKey(
                        name: "FK_h2_snapshot_games_h2_snapshot_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "ml",
                        principalTable: "h2_snapshot_runs",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_h2_snapshot_games_h2_snapshot_targets_target_hash",
                        column: x => x.target_hash,
                        principalSchema: "ml",
                        principalTable: "h2_snapshot_targets",
                        principalColumn: "hash");
                });

            migrationBuilder.CreateIndex(
                name: "IX_h2_snapshot_games_run_id_season_end_year_game_date_game_id",
                schema: "ml",
                table: "h2_snapshot_games",
                columns: new[] { "run_id", "season_end_year", "game_date", "game_id" });

            migrationBuilder.CreateIndex(
                name: "IX_h2_snapshot_runs_idempotency_key",
                schema: "ml",
                table: "h2_snapshot_runs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_h2_snapshot_runs_status_created_at",
                schema: "ml",
                table: "h2_snapshot_runs",
                columns: new[] { "status", "created_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "h2_snapshot_games",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "h2_snapshot_inputs",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "h2_snapshot_runs",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "h2_snapshot_targets",
                schema: "ml");
        }
    }
}

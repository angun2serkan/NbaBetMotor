using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class RemoveLegacySecondHalfMinutes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Permanently removes only the retired model's generated records. Back up these
            // five tables before applying; raw games, box scores, cards and datasets remain.
            migrationBuilder.DropTable(
                name: "second_half_minutes_experiment_artifacts",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "second_half_minutes_run_scores",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "second_half_minutes_experiments",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "second_half_minutes_run_games",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "second_half_minutes_runs",
                schema: "ml");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Restores the previous table definitions only. Deleted predictions, experiments
            // and scores cannot be recovered by a migration; restore their verified backup.
            migrationBuilder.CreateTable(
                name: "second_half_minutes_experiments",
                schema: "ml",
                columns: table => new
                {
                    experiment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_blocks = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    hypothesis = table.Column<string>(type: "text", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    owner_token = table.Column<Guid>(type: "uuid", nullable: true),
                    parent_experiment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    report_json = table.Column<string>(type: "text", nullable: true),
                    report_sha256 = table.Column<string>(type: "text", nullable: true),
                    request_hash = table.Column<string>(type: "text", nullable: false),
                    settings_json = table.Column<string>(type: "text", nullable: false),
                    sources_json = table.Column<string>(type: "text", nullable: false),
                    stage = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    total_blocks = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("second_half_minutes_experiments_pkey", x => x.experiment_id);
                    table.CheckConstraint("second_half_minutes_experiments_dates_check", "from_date <= to_date AND from_date >= DATE '2023-10-24' AND to_date <= DATE '2025-04-13'");
                    table.CheckConstraint("second_half_minutes_experiments_hash_check", "request_hash ~ '^[a-f0-9]{64}$' AND (report_sha256 IS NULL OR report_sha256 ~ '^[a-f0-9]{64}$')");
                    table.CheckConstraint("second_half_minutes_experiments_key_check", "length(idempotency_key) BETWEEN 1 AND 160 AND btrim(idempotency_key) <> ''");
                    table.CheckConstraint("second_half_minutes_experiments_progress_check", "completed_blocks >= 0 AND total_blocks >= completed_blocks");
                    table.CheckConstraint("second_half_minutes_experiments_report_check", "(report_json IS NULL) = (report_sha256 IS NULL) AND (status <> 'completed' OR report_json IS NOT NULL)");
                    table.CheckConstraint("second_half_minutes_experiments_status_check", "status IN ('queued','running','completed','cancelled','failed')");
                    table.ForeignKey(
                        name: "second_half_minutes_experiments_parent_fkey",
                        column: x => x.parent_experiment_id,
                        principalSchema: "ml",
                        principalTable: "second_half_minutes_experiments",
                        principalColumn: "experiment_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "second_half_minutes_runs",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    dataset_id = table.Column<long>(type: "bigint", nullable: false),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    lease_token = table.Column<Guid>(type: "uuid", nullable: true),
                    manifest_hash = table.Column<string>(type: "text", nullable: false),
                    request_hash = table.Column<string>(type: "text", nullable: false),
                    season_end_year = table.Column<int>(type: "integer", nullable: false),
                    settings_json = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("second_half_minutes_runs_pkey", x => x.run_id);
                    table.CheckConstraint("second_half_minutes_runs_dates_check", "from_date <= to_date AND from_date >= make_date(season_end_year - 1, 10, 1) AND to_date < make_date(season_end_year, 10, 1)");
                    table.CheckConstraint("second_half_minutes_runs_hashes_check", "request_hash ~ '^[a-f0-9]{64}$' AND manifest_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("second_half_minutes_runs_key_check", "length(idempotency_key) BETWEEN 1 AND 160 AND btrim(idempotency_key) <> ''");
                    table.CheckConstraint("second_half_minutes_runs_lease_check", "(lease_token IS NULL) = (lease_expires_at IS NULL)");
                    table.CheckConstraint("second_half_minutes_runs_settings_check", "jsonb_typeof(settings_json) = 'object'");
                    table.CheckConstraint("second_half_minutes_runs_status_check", "status IN ('queued','running','completed','cancelled','failed')");
                    table.ForeignKey(
                        name: "second_half_minutes_runs_dataset_fkey",
                        column: x => x.dataset_id,
                        principalSchema: "ml",
                        principalTable: "historical_player_datasets",
                        principalColumn: "dataset_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "second_half_minutes_experiment_artifacts",
                schema: "ml",
                columns: table => new
                {
                    experiment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    payload_json = table.Column<string>(type: "text", nullable: false),
                    phase = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("second_half_minutes_experiment_artifacts_pkey", x => new { x.experiment_id, x.key });
                    table.CheckConstraint("second_half_minutes_experiment_artifacts_dates_check", "from_date <= to_date AND from_date >= DATE '2023-10-24' AND to_date <= DATE '2025-04-13'");
                    table.CheckConstraint("second_half_minutes_experiment_artifacts_hash_check", "sha256 ~ '^[a-f0-9]{64}$'");
                    table.ForeignKey(
                        name: "second_half_minutes_experiment_artifacts_experiment_fkey",
                        column: x => x.experiment_id,
                        principalSchema: "ml",
                        principalTable: "second_half_minutes_experiments",
                        principalColumn: "experiment_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "second_half_minutes_run_games",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: false),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    game_date = table.Column<DateOnly>(type: "date", nullable: false),
                    prediction_json = table.Column<string>(type: "jsonb", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("second_half_minutes_run_games_pkey", x => new { x.run_id, x.game_id });
                    table.CheckConstraint("second_half_minutes_run_games_prediction_check", "(prediction_json IS NULL OR jsonb_typeof(prediction_json) = 'object') AND (status NOT IN ('predicted','completed') OR prediction_json IS NOT NULL)");
                    table.CheckConstraint("second_half_minutes_run_games_status_check", "status IN ('pending','predicted','completed','skipped','failed')");
                    table.ForeignKey(
                        name: "second_half_minutes_run_games_game_fkey",
                        column: x => x.game_id,
                        principalSchema: "nba",
                        principalTable: "games",
                        principalColumn: "game_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "second_half_minutes_run_games_run_fkey",
                        column: x => x.run_id,
                        principalSchema: "ml",
                        principalTable: "second_half_minutes_runs",
                        principalColumn: "run_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "second_half_minutes_run_scores",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<Guid>(type: "uuid", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: false),
                    revision = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    label_status = table.Column<string>(type: "text", nullable: false),
                    score_json = table.Column<string>(type: "jsonb", nullable: false),
                    truth_hash = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("second_half_minutes_run_scores_pkey", x => new { x.run_id, x.game_id, x.revision });
                    table.CheckConstraint("second_half_minutes_run_scores_label_status_check", "label_status IN ('valid','missing','review_excluded')");
                    table.CheckConstraint("second_half_minutes_run_scores_payload_check", "jsonb_typeof(score_json) = 'object'");
                    table.CheckConstraint("second_half_minutes_run_scores_revision_check", "revision > 0");
                    table.CheckConstraint("second_half_minutes_run_scores_truth_hash_check", "truth_hash ~ '^[a-f0-9]{64}$'");
                    table.ForeignKey(
                        name: "second_half_minutes_run_scores_game_fkey",
                        columns: x => new { x.run_id, x.game_id },
                        principalSchema: "ml",
                        principalTable: "second_half_minutes_run_games",
                        principalColumns: new[] { "run_id", "game_id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "second_half_minutes_experiments_queue_idx",
                schema: "ml",
                table: "second_half_minutes_experiments",
                columns: new[] { "status", "created_at", "experiment_id" });

            migrationBuilder.CreateIndex(
                name: "second_half_minutes_experiments_request_key",
                schema: "ml",
                table: "second_half_minutes_experiments",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "second_half_minutes_run_games_game_idx",
                schema: "ml",
                table: "second_half_minutes_run_games",
                column: "game_id");

            migrationBuilder.CreateIndex(
                name: "second_half_minutes_run_games_queue_idx",
                schema: "ml",
                table: "second_half_minutes_run_games",
                columns: new[] { "run_id", "status", "game_date", "game_id" });

            migrationBuilder.CreateIndex(
                name: "second_half_minutes_runs_dataset_idx",
                schema: "ml",
                table: "second_half_minutes_runs",
                column: "dataset_id");

            migrationBuilder.CreateIndex(
                name: "second_half_minutes_runs_idempotency_key",
                schema: "ml",
                table: "second_half_minutes_runs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "second_half_minutes_runs_queue_idx",
                schema: "ml",
                table: "second_half_minutes_runs",
                columns: new[] { "status", "created_at", "run_id" });
        }
    }
}

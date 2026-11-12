using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddSecondHalfMinutesExperiments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "second_half_minutes_experiments",
                schema: "ml",
                columns: table => new
                {
                    experiment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parent_experiment_id = table.Column<Guid>(type: "uuid", nullable: true),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    request_hash = table.Column<string>(type: "text", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    hypothesis = table.Column<string>(type: "text", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    settings_json = table.Column<string>(type: "text", nullable: false),
                    sources_json = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    stage = table.Column<string>(type: "text", nullable: false),
                    completed_blocks = table.Column<int>(type: "integer", nullable: false),
                    total_blocks = table.Column<int>(type: "integer", nullable: false),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    report_json = table.Column<string>(type: "text", nullable: true),
                    report_sha256 = table.Column<string>(type: "text", nullable: true),
                    owner_token = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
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
                name: "second_half_minutes_experiment_artifacts",
                schema: "ml",
                columns: table => new
                {
                    experiment_id = table.Column<Guid>(type: "uuid", nullable: false),
                    key = table.Column<string>(type: "text", nullable: false),
                    phase = table.Column<string>(type: "text", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    payload_json = table.Column<string>(type: "text", nullable: false),
                    sha256 = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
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
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "second_half_minutes_experiment_artifacts",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "second_half_minutes_experiments",
                schema: "ml");
        }
    }
}

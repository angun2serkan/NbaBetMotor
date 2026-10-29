using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddAnnualCardManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "annual_card_jobs",
                schema: "ml",
                columns: table => new
                {
                    job_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    parent_job_id = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    readiness_status = table.Column<string>(type: "text", nullable: false),
                    snapshot_id = table.Column<long>(type: "bigint", nullable: true),
                    run_id = table.Column<long>(type: "bigint", nullable: true),
                    publication_id = table.Column<long>(type: "bigint", nullable: true),
                    expected_head_publication_id = table.Column<long>(type: "bigint", nullable: true),
                    game_count = table.Column<int>(type: "integer", nullable: true),
                    player_count = table.Column<int>(type: "integer", nullable: true),
                    excluded_game_count = table.Column<int>(type: "integer", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    message = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("annual_card_jobs_pkey", x => x.job_id);
                    table.CheckConstraint("annual_card_jobs_counts_check", "game_count >= 0 AND player_count >= 0 AND excluded_game_count >= 0 AND excluded_game_count <= game_count");
                    table.CheckConstraint("annual_card_jobs_key_check", "length(btrim(idempotency_key)) BETWEEN 1 AND 160");
                    table.CheckConstraint("annual_card_jobs_readiness_check", "readiness_status IN ('unknown','ready','waiting_source','blocked_quality')");
                    table.CheckConstraint("annual_card_jobs_status_check", "status IN ('queued','capturing','running','cancel_requested','succeeded','partial','failed','cancelled','interrupted')");
                    table.CheckConstraint("annual_card_jobs_success_check", "status <> 'succeeded' OR (snapshot_id IS NOT NULL AND run_id IS NOT NULL AND publication_id IS NOT NULL)");
                    table.CheckConstraint("annual_card_jobs_year_check", "season_end_year BETWEEN 1947 AND 9998");
                    table.ForeignKey(
                        name: "FK_annual_card_jobs_annual_card_jobs_parent_job_id",
                        column: x => x.parent_job_id,
                        principalSchema: "ml",
                        principalTable: "annual_card_jobs",
                        principalColumn: "job_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_annual_card_jobs_card_generation_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "ml",
                        principalTable: "card_generation_runs",
                        principalColumn: "run_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_annual_card_jobs_card_input_snapshots_snapshot_id",
                        column: x => x.snapshot_id,
                        principalSchema: "ml",
                        principalTable: "card_input_snapshots",
                        principalColumn: "snapshot_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_annual_card_jobs_card_publications_expected_head_publicatio~",
                        column: x => x.expected_head_publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_annual_card_jobs_card_publications_publication_id",
                        column: x => x.publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_annual_card_jobs_seasons_season_end_year",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "annual_card_jobs_idempotency_key",
                schema: "ml",
                table: "annual_card_jobs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "annual_card_jobs_status_idx",
                schema: "ml",
                table: "annual_card_jobs",
                columns: new[] { "status", "job_id" });
            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX annual_card_jobs_one_active ON ml.annual_card_jobs ((true))
                  WHERE status IN ('queued','capturing','running','cancel_requested');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS (SELECT 1 FROM ml.annual_card_jobs) THEN
                        RAISE EXCEPTION 'Cannot remove annual generation audit infrastructure while jobs use it';
                    END IF;
                END $guard$;
                """);
            migrationBuilder.DropTable(
                name: "annual_card_jobs",
                schema: "ml");
        }
    }
}

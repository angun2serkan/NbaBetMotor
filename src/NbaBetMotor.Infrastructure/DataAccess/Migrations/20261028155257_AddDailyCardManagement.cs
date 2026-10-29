using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddDailyCardManagement : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "card_input_snapshots_review_policy_check",
                schema: "ml",
                table: "card_input_snapshots");

            migrationBuilder.CreateTable(
                name: "daily_card_jobs",
                schema: "ml",
                columns: table => new
                {
                    job_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reference_publication_id = table.Column<long>(type: "bigint", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    parent_job_id = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("daily_card_jobs_pkey", x => x.job_id);
                    table.CheckConstraint("daily_card_jobs_dates_check", "from_date >= make_date(season_end_year - 1,10,1) AND to_date <= make_date(season_end_year,10,1) AND to_date >= from_date AND to_date - from_date < 366");
                    table.CheckConstraint("daily_card_jobs_key_check", "length(btrim(idempotency_key)) BETWEEN 1 AND 160");
                    table.CheckConstraint("daily_card_jobs_status_check", "status IN ('queued','running','cancel_requested','succeeded','partial','failed','cancelled','interrupted')");
                    table.ForeignKey(
                        name: "FK_daily_card_jobs_card_publications_reference_publication_id",
                        column: x => x.reference_publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_card_jobs_daily_card_jobs_parent_job_id",
                        column: x => x.parent_job_id,
                        principalSchema: "ml",
                        principalTable: "daily_card_jobs",
                        principalColumn: "job_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_card_jobs_seasons_season_end_year",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "daily_card_job_days",
                schema: "ml",
                columns: table => new
                {
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    as_of_date_exclusive = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    snapshot_id = table.Column<long>(type: "bigint", nullable: true),
                    run_id = table.Column<long>(type: "bigint", nullable: true),
                    publication_id = table.Column<long>(type: "bigint", nullable: true),
                    expected_head_publication_id = table.Column<long>(type: "bigint", nullable: true),
                    game_count = table.Column<int>(type: "integer", nullable: true),
                    player_count = table.Column<int>(type: "integer", nullable: true),
                    excluded_game_count = table.Column<int>(type: "integer", nullable: true),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    message = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("daily_card_job_days_pkey", x => new { x.job_id, x.as_of_date_exclusive });
                    table.CheckConstraint("daily_card_job_days_counts_check", "game_count >= 0 AND player_count >= 0 AND excluded_game_count >= 0 AND excluded_game_count <= game_count");
                    table.CheckConstraint("daily_card_job_days_status_check", "status IN ('queued','capturing','running','succeeded','partial','failed','waiting_source','blocked_quality','cancelled','interrupted')");
                    table.CheckConstraint("daily_card_job_days_success_check", "status <> 'succeeded' OR (snapshot_id IS NOT NULL AND run_id IS NOT NULL AND publication_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_daily_card_job_days_card_generation_runs_run_id",
                        column: x => x.run_id,
                        principalSchema: "ml",
                        principalTable: "card_generation_runs",
                        principalColumn: "run_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_card_job_days_card_input_snapshots_snapshot_id",
                        column: x => x.snapshot_id,
                        principalSchema: "ml",
                        principalTable: "card_input_snapshots",
                        principalColumn: "snapshot_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_card_job_days_card_publications_expected_head_publica~",
                        column: x => x.expected_head_publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_card_job_days_card_publications_publication_id",
                        column: x => x.publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_daily_card_job_days_daily_card_jobs_job_id",
                        column: x => x.job_id,
                        principalSchema: "ml",
                        principalTable: "daily_card_jobs",
                        principalColumn: "job_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "card_input_snapshots_review_policy_check",
                schema: "ml",
                table: "card_input_snapshots",
                sql: "review_policy IN ('block', 'exclude_pending_reviews_v1')");

            migrationBuilder.CreateIndex(
                name: "daily_card_jobs_idempotency_key",
                schema: "ml",
                table: "daily_card_jobs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "daily_card_jobs_status_idx",
                schema: "ml",
                table: "daily_card_jobs",
                columns: new[] { "status", "job_id" });
            migrationBuilder.Sql(Sql.PlayerCardDailyReviewExclusionGuards.InstallSql);
            migrationBuilder.Sql("""
                CREATE UNIQUE INDEX daily_card_jobs_one_active ON ml.daily_card_jobs ((true))
                  WHERE status IN ('queued','running','cancel_requested');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS (SELECT 1 FROM ml.card_input_snapshots WHERE kind = 'daily' AND review_policy <> 'block')
                       OR EXISTS (SELECT 1 FROM ml.daily_card_jobs) THEN
                        RAISE EXCEPTION 'Cannot remove daily generation audit infrastructure while snapshots or jobs use it';
                    END IF;
                END $guard$;
                """);
            migrationBuilder.Sql(Sql.PlayerCardDailyReviewExclusionGuards.RemoveSql);
            migrationBuilder.DropTable(
                name: "daily_card_job_days",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "daily_card_jobs",
                schema: "ml");

            migrationBuilder.DropCheckConstraint(
                name: "card_input_snapshots_review_policy_check",
                schema: "ml",
                table: "card_input_snapshots");

            migrationBuilder.AddCheckConstraint(
                name: "card_input_snapshots_review_policy_check",
                schema: "ml",
                table: "card_input_snapshots",
                sql: "review_policy = 'block' OR (kind = 'annual' AND review_policy = 'exclude_pending_reviews_v1')");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddDataReviews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "scrape_run_games_status_check",
                schema: "nba",
                table: "scrape_run_games");

            migrationBuilder.CreateTable(
                name: "data_review_cases",
                schema: "nba",
                columns: table => new
                {
                    review_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    game_id = table.Column<long>(type: "bigint", nullable: false),
                    source_snapshot_id = table.Column<long>(type: "bigint", nullable: false),
                    source_fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_json = table.Column<string>(type: "jsonb", nullable: false),
                    draft_json = table.Column<string>(type: "jsonb", nullable: false),
                    issues_json = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    keeps_approved_data = table.Column<bool>(type: "boolean", nullable: false),
                    is_current = table.Column<bool>(type: "boolean", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    reviewer = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("data_review_cases_pkey", x => x.review_id);
                    table.CheckConstraint("data_review_cases_status_check", "status IN ('pending','draft','approved','superseded')");
                    table.CheckConstraint("data_review_cases_version_check", "version > 0");
                    table.ForeignKey(
                        name: "FK_data_review_cases_games_game_id",
                        column: x => x.game_id,
                        principalSchema: "nba",
                        principalTable: "games",
                        principalColumn: "game_id");
                    table.ForeignKey(
                        name: "FK_data_review_cases_source_snapshots_source_snapshot_id",
                        column: x => x.source_snapshot_id,
                        principalSchema: "nba",
                        principalTable: "source_snapshots",
                        principalColumn: "snapshot_id");
                });

            migrationBuilder.CreateTable(
                name: "data_review_changes",
                schema: "nba",
                columns: table => new
                {
                    change_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    review_id = table.Column<long>(type: "bigint", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    changes_json = table.Column<string>(type: "jsonb", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    reviewer = table.Column<string>(type: "text", nullable: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("data_review_changes_pkey", x => x.change_id);
                    table.ForeignKey(
                        name: "FK_data_review_changes_data_review_cases_review_id",
                        column: x => x.review_id,
                        principalSchema: "nba",
                        principalTable: "data_review_cases",
                        principalColumn: "review_id");
                });

            migrationBuilder.AddCheckConstraint(
                name: "scrape_run_games_status_check",
                schema: "nba",
                table: "scrape_run_games",
                sql: "(status = ANY (ARRAY['pending'::text, 'processing'::text, 'succeeded'::text, 'already_saved'::text, 'failed'::text, 'interrupted'::text, 'not_ready'::text, 'excluded'::text, 'needs_review'::text]))");

            migrationBuilder.CreateIndex(
                name: "data_review_cases_current_idx",
                schema: "nba",
                table: "data_review_cases",
                column: "game_id",
                unique: true,
                filter: "is_current");

            migrationBuilder.CreateIndex(
                name: "data_review_changes_version_idx",
                schema: "nba",
                table: "data_review_changes",
                columns: new[] { "review_id", "version" },
                unique: true);
            migrationBuilder.Sql(ReadSql("ReviewAwareViews.sql"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DO $$ BEGIN IF EXISTS (SELECT 1 FROM nba.data_review_cases) THEN RAISE EXCEPTION 'Review history must be preserved; downgrade refused.'; END IF; END $$;");
            migrationBuilder.Sql(ReadSql("BeforeReviewViews.sql"));
            migrationBuilder.DropTable(
                name: "data_review_changes",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "data_review_cases",
                schema: "nba");

            migrationBuilder.DropCheckConstraint(
                name: "scrape_run_games_status_check",
                schema: "nba",
                table: "scrape_run_games");

            migrationBuilder.AddCheckConstraint(
                name: "scrape_run_games_status_check",
                schema: "nba",
                table: "scrape_run_games",
                sql: "(status = ANY (ARRAY['pending'::text, 'processing'::text, 'succeeded'::text, 'already_saved'::text, 'failed'::text, 'interrupted'::text, 'not_ready'::text, 'excluded'::text]))");
        }
        private static string ReadSql(string name)
        {
            using var stream = typeof(AddDataReviews).Assembly.GetManifestResourceStream(
                "NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql." + name)
                ?? throw new InvalidOperationException("Missing migration resource: " + name);
            using var reader = new System.IO.StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}

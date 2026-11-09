using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddHalftimeTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "source_url",
                schema: "nba",
                table: "halftime_observations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "halftime_tracking",
                schema: "nba",
                columns: table => new
                {
                    nba_game_id = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    fixture_home_team = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    fixture_away_team = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    fixture_scheduled_start_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    first_revision = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    stage = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    level = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    last_checked_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    next_attempt_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    halftime_confirmed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    retry_count = table.Column<int>(type: "integer", nullable: false),
                    pending_capture_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("halftime_tracking_pkey", x => x.nba_game_id);
                    table.CheckConstraint("halftime_tracking_counts_check", "attempt_count > 0 AND retry_count BETWEEN 0 AND attempt_count");
                    table.CheckConstraint("halftime_tracking_revision_check", "first_revision > 0 AND revision >= first_revision");
                    table.CheckConstraint("halftime_tracking_status_check", "status IN ('waiting', 'watching', 'captured', 'partial', 'missed', 'source-error', 'postponed', 'expired')");
                    table.ForeignKey(
                        name: "halftime_tracking_fixture_fkey",
                        column: x => x.nba_game_id,
                        principalSchema: "nba",
                        principalTable: "halftime_games",
                        principalColumn: "nba_game_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "halftime_tracking_events",
                schema: "nba",
                columns: table => new
                {
                    event_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    nba_game_id = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    stage = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    level = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    message = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    occurred_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false),
                    retry_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("halftime_tracking_events_pkey", x => x.event_id);
                    table.ForeignKey(
                        name: "halftime_tracking_events_fixture_fkey",
                        column: x => x.nba_game_id,
                        principalSchema: "nba",
                        principalTable: "halftime_games",
                        principalColumn: "nba_game_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "halftime_tracking_events_revision_key",
                schema: "nba",
                table: "halftime_tracking_events",
                columns: new[] { "nba_game_id", "revision" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "halftime_tracking",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "halftime_tracking_events",
                schema: "nba");

            migrationBuilder.DropColumn(
                name: "source_url",
                schema: "nba",
                table: "halftime_observations");
        }
    }
}

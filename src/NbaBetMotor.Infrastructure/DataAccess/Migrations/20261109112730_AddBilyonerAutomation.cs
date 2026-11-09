using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddBilyonerAutomation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_schedule_managed",
                schema: "nba",
                table: "halftime_games",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "bilyoner_automation_state",
                schema: "nba",
                columns: table => new
                {
                    id = table.Column<short>(type: "smallint", nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false),
                    last_browser_seen_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("bilyoner_automation_state_pkey", x => x.id);
                    table.CheckConstraint("bilyoner_automation_state_singleton", "id = 1");
                });

            migrationBuilder.CreateTable(
                name: "bilyoner_browser_jobs",
                schema: "nba",
                columns: table => new
                {
                    nba_game_id = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    last_snapshot_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: true),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("bilyoner_browser_jobs_pkey", x => x.nba_game_id);
                    table.ForeignKey(
                        name: "bilyoner_browser_jobs_fixture_fkey",
                        column: x => x.nba_game_id,
                        principalSchema: "nba",
                        principalTable: "halftime_games",
                        principalColumn: "nba_game_id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bilyoner_automation_state",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "bilyoner_browser_jobs",
                schema: "nba");

            migrationBuilder.DropColumn(
                name: "is_schedule_managed",
                schema: "nba",
                table: "halftime_games");
        }
    }
}

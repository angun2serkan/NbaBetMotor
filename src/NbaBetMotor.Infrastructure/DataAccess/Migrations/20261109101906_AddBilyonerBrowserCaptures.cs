using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddBilyonerBrowserCaptures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "first_second_half_at_utc",
                schema: "nba",
                table: "halftime_tracking",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_confirmed_halftime_at_utc",
                schema: "nba",
                table: "halftime_tracking",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "bilyoner_browser_captures",
                schema: "nba",
                columns: table => new
                {
                    nba_game_id = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    event_id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    observed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    source_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    team1 = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    team2 = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    team1_is_home = table.Column<bool>(type: "boolean", nullable: false),
                    browser_clock = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    received_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    nba_confirmed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    nba_verified_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    markets_json = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("bilyoner_browser_captures_pkey", x => new { x.nba_game_id, x.event_id, x.observed_at_utc });
                    table.CheckConstraint("bilyoner_browser_captures_event_id_check", "event_id ~ '^[0-9]{1,32}$'");
                    table.CheckConstraint("bilyoner_browser_captures_markets_check", "jsonb_typeof(markets_json) = 'object'");
                    table.CheckConstraint("bilyoner_browser_captures_teams_check", "btrim(team1) <> '' AND btrim(team2) <> '' AND team1 <> team2");
                    table.CheckConstraint("bilyoner_browser_captures_time_check", "nba_confirmed_at_utc <= observed_at_utc AND observed_at_utc <= nba_verified_at_utc\nAND observed_at_utc <= received_at_utc AND nba_verified_at_utc <= recorded_at_utc\nAND received_at_utc <= recorded_at_utc");
                    table.ForeignKey(
                        name: "bilyoner_browser_captures_fixture_fkey",
                        column: x => x.nba_game_id,
                        principalSchema: "nba",
                        principalTable: "halftime_games",
                        principalColumn: "nba_game_id",
                        onDelete: ReferentialAction.Restrict);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bilyoner_browser_captures",
                schema: "nba");

            migrationBuilder.DropColumn(
                name: "first_second_half_at_utc",
                schema: "nba",
                table: "halftime_tracking");

            migrationBuilder.DropColumn(
                name: "last_confirmed_halftime_at_utc",
                schema: "nba",
                table: "halftime_tracking");
        }
    }
}

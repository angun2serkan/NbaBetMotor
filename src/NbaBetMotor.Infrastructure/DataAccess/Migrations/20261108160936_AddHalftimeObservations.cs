using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddHalftimeObservations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "halftime_games",
                schema: "nba",
                columns: table => new
                {
                    nba_game_id = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    home_team = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    away_team = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    scheduled_start_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("halftime_games_pkey", x => x.nba_game_id);
                    table.CheckConstraint("halftime_games_nba_id_check", "nba_game_id ~ '^[0-9]{10}$'");
                    table.CheckConstraint("halftime_games_teams_check", "btrim(home_team) <> '' AND btrim(away_team) <> ''");
                    table.ForeignKey(
                        name: "halftime_games_game_fkey",
                        column: x => x.game_id,
                        principalSchema: "nba",
                        principalTable: "games",
                        principalColumn: "game_id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "halftime_observations",
                schema: "nba",
                columns: table => new
                {
                    nba_game_id = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    confirmed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    observed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    home_score = table.Column<short>(type: "smallint", nullable: true),
                    away_score = table.Column<short>(type: "smallint", nullable: true),
                    statistics_json = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("halftime_observations_pkey", x => x.nba_game_id);
                    table.CheckConstraint("halftime_observations_score_check", "home_score >= 0 AND away_score >= 0");
                    table.CheckConstraint("halftime_observations_time_check", "(confirmed_at_utc IS NULL OR confirmed_at_utc <= observed_at_utc) AND observed_at_utc <= recorded_at_utc");
                    table.ForeignKey(
                        name: "halftime_observations_fixture_fkey",
                        column: x => x.nba_game_id,
                        principalSchema: "nba",
                        principalTable: "halftime_games",
                        principalColumn: "nba_game_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "manual_halftime_odds_observations",
                schema: "nba",
                columns: table => new
                {
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    nba_game_id = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    observed_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    recorded_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    team1_is_home = table.Column<bool>(type: "boolean", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("manual_halftime_odds_observations_pkey", x => x.submission_id);
                    table.CheckConstraint("manual_halftime_odds_submission_check", "submission_id <> '00000000-0000-0000-0000-000000000000'");
                    table.CheckConstraint("manual_halftime_odds_time_check", "observed_at_utc <= recorded_at_utc");
                    table.ForeignKey(
                        name: "manual_halftime_odds_fixture_fkey",
                        column: x => x.nba_game_id,
                        principalSchema: "nba",
                        principalTable: "halftime_games",
                        principalColumn: "nba_game_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "manual_halftime_odds_lines",
                schema: "nba",
                columns: table => new
                {
                    submission_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_no = table.Column<short>(type: "smallint", nullable: false),
                    market = table.Column<string>(type: "text", nullable: false),
                    line = table.Column<decimal>(type: "numeric", nullable: false),
                    over_odds = table.Column<decimal>(type: "numeric", nullable: true),
                    under_odds = table.Column<decimal>(type: "numeric", nullable: true),
                    team1_odds = table.Column<decimal>(type: "numeric", nullable: true),
                    team2_odds = table.Column<decimal>(type: "numeric", nullable: true),
                    handicap_side = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("manual_halftime_odds_lines_pkey", x => new { x.submission_id, x.line_no });
                    table.CheckConstraint("manual_halftime_odds_lines_line_check", "line <= 999.99 AND line = round(line, 2)");
                    table.CheckConstraint("manual_halftime_odds_lines_market_check", "(market = 'total' AND line > 0 AND handicap_side IS NULL\n    AND team1_odds IS NULL AND team2_odds IS NULL AND (over_odds IS NOT NULL OR under_odds IS NOT NULL))\nOR (market = 'handicap' AND line >= 0 AND handicap_side IS NOT NULL AND handicap_side IN ('team1', 'team2')\n    AND over_odds IS NULL AND under_odds IS NULL AND (team1_odds IS NOT NULL OR team2_odds IS NOT NULL))");
                    table.CheckConstraint("manual_halftime_odds_lines_number_check", "line_no >= 0");
                    table.CheckConstraint("manual_halftime_odds_lines_prices_check", "(over_odds IS NULL OR (over_odds BETWEEN 1 AND 999.99 AND over_odds = round(over_odds, 2)))\nAND (under_odds IS NULL OR (under_odds BETWEEN 1 AND 999.99 AND under_odds = round(under_odds, 2)))\nAND (team1_odds IS NULL OR (team1_odds BETWEEN 1 AND 999.99 AND team1_odds = round(team1_odds, 2)))\nAND (team2_odds IS NULL OR (team2_odds BETWEEN 1 AND 999.99 AND team2_odds = round(team2_odds, 2)))");
                    table.ForeignKey(
                        name: "manual_halftime_odds_lines_observation_fkey",
                        column: x => x.submission_id,
                        principalSchema: "nba",
                        principalTable: "manual_halftime_odds_observations",
                        principalColumn: "submission_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "halftime_games_game_key",
                schema: "nba",
                table: "halftime_games",
                column: "game_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "halftime_games_start_idx",
                schema: "nba",
                table: "halftime_games",
                columns: new[] { "scheduled_start_at_utc", "nba_game_id" });

            migrationBuilder.CreateIndex(
                name: "manual_halftime_odds_game_observed_idx",
                schema: "nba",
                table: "manual_halftime_odds_observations",
                columns: new[] { "nba_game_id", "observed_at_utc", "submission_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "halftime_observations",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "manual_halftime_odds_lines",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "manual_halftime_odds_observations",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "halftime_games",
                schema: "nba");
        }
    }
}

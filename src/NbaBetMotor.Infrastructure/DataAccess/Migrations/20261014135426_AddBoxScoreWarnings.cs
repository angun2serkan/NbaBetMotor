using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddBoxScoreWarnings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "box_score_warnings",
                schema: "nba",
                columns: table => new
                {
                    warning_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    game_id = table.Column<long>(type: "bigint", nullable: false),
                    team_season_id = table.Column<long>(type: "bigint", nullable: false),
                    player_id = table.Column<long>(type: "bigint", nullable: true),
                    scope_no = table.Column<short>(type: "smallint", nullable: false),
                    dataset = table.Column<string>(type: "text", nullable: false),
                    statistic = table.Column<string>(type: "text", nullable: false),
                    source_statistic = table.Column<string>(type: "text", nullable: false),
                    raw_value = table.Column<string>(type: "text", nullable: false),
                    reason = table.Column<string>(type: "text", nullable: false),
                    source_snapshot_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("box_score_warnings_pkey", x => x.warning_id);
                    table.CheckConstraint("box_score_warnings_subject_check", "(dataset IN ('player_basic','player_advanced') AND player_id IS NOT NULL) OR (dataset IN ('team_basic','team_advanced') AND player_id IS NULL)");
                    table.ForeignKey(
                        name: "box_score_warnings_player_fk",
                        columns: x => new { x.game_id, x.player_id },
                        principalSchema: "nba",
                        principalTable: "game_players",
                        principalColumns: new[] { "game_id", "player_id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "box_score_warnings_scope_fk",
                        columns: x => new { x.game_id, x.scope_no },
                        principalSchema: "nba",
                        principalTable: "game_scopes",
                        principalColumns: new[] { "game_id", "scope_no" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "box_score_warnings_snapshot_fk",
                        column: x => x.source_snapshot_id,
                        principalSchema: "nba",
                        principalTable: "source_snapshots",
                        principalColumn: "snapshot_id");
                    table.ForeignKey(
                        name: "box_score_warnings_team_fk",
                        columns: x => new { x.game_id, x.team_season_id },
                        principalSchema: "nba",
                        principalTable: "game_teams",
                        principalColumns: new[] { "game_id", "team_season_id" });
                });

            migrationBuilder.CreateIndex(
                name: "box_score_warnings_game_scope_idx",
                schema: "nba",
                table: "box_score_warnings",
                columns: new[] { "game_id", "scope_no", "team_season_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "box_score_warnings",
                schema: "nba");
        }
    }
}

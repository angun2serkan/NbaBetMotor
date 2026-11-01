using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddHistoricalFullReviewExclusion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "historical_card_source_games_roster_check",
                schema: "ml",
                table: "historical_card_source_games");

            migrationBuilder.AddColumn<string>(
                name: "exclusion_policy",
                schema: "ml",
                table: "historical_card_sources",
                type: "text",
                nullable: false,
                defaultValue: "retain_review_rosters_v1");

            migrationBuilder.AddCheckConstraint(
                name: "historical_card_sources_exclusion_policy_check",
                schema: "ml",
                table: "historical_card_sources",
                sql: "exclusion_policy IN ('retain_review_rosters_v1','exclude_review_games_v2')");

            migrationBuilder.AddCheckConstraint(
                name: "historical_card_source_games_roster_check",
                schema: "ml",
                table: "historical_card_source_games",
                sql: "ml.card_storage_ids_valid(roster_player_ids, is_excluded)");

            migrationBuilder.Sql(Sql.HistoricalFullReviewExclusionGuards.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql.HistoricalFullReviewExclusionGuards.RefuseAuditDowngradeSql);
            migrationBuilder.Sql(Sql.HistoricalFullReviewExclusionGuards.RemoveSql);

            migrationBuilder.DropCheckConstraint(
                name: "historical_card_sources_exclusion_policy_check",
                schema: "ml",
                table: "historical_card_sources");

            migrationBuilder.DropCheckConstraint(
                name: "historical_card_source_games_roster_check",
                schema: "ml",
                table: "historical_card_source_games");

            migrationBuilder.DropColumn(
                name: "exclusion_policy",
                schema: "ml",
                table: "historical_card_sources");

            migrationBuilder.AddCheckConstraint(
                name: "historical_card_source_games_roster_check",
                schema: "ml",
                table: "historical_card_source_games",
                sql: "ml.card_storage_ids_valid(roster_player_ids, false)");
        }
    }
}

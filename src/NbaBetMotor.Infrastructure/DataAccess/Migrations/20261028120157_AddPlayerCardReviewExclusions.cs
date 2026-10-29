using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddPlayerCardReviewExclusions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "excluded_games_json",
                schema: "ml",
                table: "card_input_snapshots",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "review_policy",
                schema: "ml",
                table: "card_input_snapshots",
                type: "text",
                nullable: false,
                defaultValue: "block");

            migrationBuilder.AddCheckConstraint(
                name: "card_input_snapshots_excluded_games_json_check",
                schema: "ml",
                table: "card_input_snapshots",
                sql: "jsonb_typeof(excluded_games_json) = 'array' AND NOT jsonb_path_exists(excluded_games_json, '$[*] ? (@.type() != \"object\")') AND (review_policy <> 'block' OR excluded_games_json = '[]'::jsonb)");

            migrationBuilder.AddCheckConstraint(
                name: "card_input_snapshots_review_policy_check",
                schema: "ml",
                table: "card_input_snapshots",
                sql: "review_policy = 'block' OR (kind = 'annual' AND review_policy = 'exclude_pending_reviews_v1')");
            migrationBuilder.Sql(Sql.PlayerCardReviewExclusionGuards.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS (SELECT 1 FROM ml.card_input_snapshots
                               WHERE review_policy <> 'block' OR excluded_games_json <> '[]'::jsonb) THEN
                        RAISE EXCEPTION 'Cannot remove review-exclusion audit fields while versioned snapshots use them';
                    END IF;
                END $guard$;
                """);
            migrationBuilder.Sql(Sql.PlayerCardReviewExclusionGuards.RemoveSql);
            migrationBuilder.DropCheckConstraint(
                name: "card_input_snapshots_excluded_games_json_check",
                schema: "ml",
                table: "card_input_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "card_input_snapshots_review_policy_check",
                schema: "ml",
                table: "card_input_snapshots");

            migrationBuilder.DropColumn(
                name: "excluded_games_json",
                schema: "ml",
                table: "card_input_snapshots");

            migrationBuilder.DropColumn(
                name: "review_policy",
                schema: "ml",
                table: "card_input_snapshots");
        }
    }
}

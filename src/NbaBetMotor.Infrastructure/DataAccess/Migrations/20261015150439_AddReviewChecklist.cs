using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddReviewChecklist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "confirmed_checks_json",
                schema: "nba",
                table: "data_review_changes",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<string>(
                name: "confirmed_checks_json",
                schema: "nba",
                table: "data_review_cases",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "confirmed_checks_json",
                schema: "nba",
                table: "data_review_changes");

            migrationBuilder.DropColumn(
                name: "confirmed_checks_json",
                schema: "nba",
                table: "data_review_cases");
        }
    }
}

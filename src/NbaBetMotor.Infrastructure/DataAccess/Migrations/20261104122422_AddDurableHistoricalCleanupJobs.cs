using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddDurableHistoricalCleanupJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "historical_player_datasets_status_check",
                schema: "ml",
                table: "historical_player_datasets");

            migrationBuilder.AddColumn<Guid>(
                name: "cleanup_job_id",
                schema: "ml",
                table: "historical_player_datasets",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "historical_player_datasets_cleanup_check",
                schema: "ml",
                table: "historical_player_datasets",
                sql: "(status = 'deleting') = (cleanup_job_id IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "historical_player_datasets_status_check",
                schema: "ml",
                table: "historical_player_datasets",
                sql: "status IN ('building','published','failed','deleting')");

            migrationBuilder.Sql(Sql.HistoricalCleanupJobGuards.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql.HistoricalCleanupJobGuards.RemoveSql);

            migrationBuilder.DropCheckConstraint(
                name: "historical_player_datasets_cleanup_check",
                schema: "ml",
                table: "historical_player_datasets");

            migrationBuilder.DropCheckConstraint(
                name: "historical_player_datasets_status_check",
                schema: "ml",
                table: "historical_player_datasets");

            migrationBuilder.DropColumn(
                name: "cleanup_job_id",
                schema: "ml",
                table: "historical_player_datasets");

            migrationBuilder.AddCheckConstraint(
                name: "historical_player_datasets_status_check",
                schema: "ml",
                table: "historical_player_datasets",
                sql: "status IN ('building','published','failed')");
        }
    }
}

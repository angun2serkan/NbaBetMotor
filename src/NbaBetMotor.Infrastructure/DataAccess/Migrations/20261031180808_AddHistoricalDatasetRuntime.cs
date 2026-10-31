using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddHistoricalDatasetRuntime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "historical_dataset_jobs_status_check",
                schema: "ml",
                table: "historical_dataset_jobs");

            migrationBuilder.AddCheckConstraint(
                name: "historical_dataset_jobs_prepared_check",
                schema: "ml",
                table: "historical_dataset_jobs",
                sql: "status <> 'prepared' OR (source_id IS NOT NULL AND dataset_id IS NOT NULL AND completed_at IS NOT NULL AND last_completed_date IS NOT NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "historical_dataset_jobs_status_check",
                schema: "ml",
                table: "historical_dataset_jobs",
                sql: "status IN ('queued','capturing','running','cancel_requested','prepared','succeeded','partial','failed','cancelled','interrupted')");
            migrationBuilder.Sql(Sql.HistoricalDatasetRuntimeGuards.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS(SELECT 1 FROM ml.historical_dataset_jobs) THEN
                        RAISE EXCEPTION 'Cannot remove historical runtime ownership while job audit exists' USING ERRCODE='23514';
                    END IF;
                END $guard$;
                """);
            migrationBuilder.Sql(Sql.HistoricalDatasetRuntimeGuards.RemoveSql);
            migrationBuilder.DropCheckConstraint(
                name: "historical_dataset_jobs_prepared_check",
                schema: "ml",
                table: "historical_dataset_jobs");

            migrationBuilder.DropCheckConstraint(
                name: "historical_dataset_jobs_status_check",
                schema: "ml",
                table: "historical_dataset_jobs");

            migrationBuilder.AddCheckConstraint(
                name: "historical_dataset_jobs_status_check",
                schema: "ml",
                table: "historical_dataset_jobs",
                sql: "status IN ('queued','capturing','running','cancel_requested','succeeded','partial','failed','cancelled','interrupted')");
        }
    }
}

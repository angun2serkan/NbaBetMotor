using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddHistoricalDatasetCaptureRequests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "expected_source_hash",
                schema: "ml",
                table: "historical_dataset_jobs",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "source_selection_mode",
                schema: "ml",
                table: "historical_dataset_jobs",
                type: "text",
                nullable: false,
                defaultValue: "frozen");

            migrationBuilder.AddCheckConstraint(
                name: "historical_dataset_jobs_capture_bindings_check",
                schema: "ml",
                table: "historical_dataset_jobs",
                sql: "source_selection_mode <> 'capture_expected' OR ((source_id IS NULL) = (dataset_id IS NULL) AND (status NOT IN ('running','prepared','succeeded') OR (source_id IS NOT NULL AND dataset_id IS NOT NULL)))");

            migrationBuilder.AddCheckConstraint(
                name: "historical_dataset_jobs_source_selection_check",
                schema: "ml",
                table: "historical_dataset_jobs",
                sql: "(source_selection_mode = 'frozen' AND expected_source_hash IS NULL) OR (source_selection_mode = 'capture_expected' AND expected_source_hash IS NOT NULL AND expected_source_hash ~ '^[a-f0-9]{64}$')");

            migrationBuilder.Sql(Sql.HistoricalDatasetCaptureGuards.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql.HistoricalDatasetCaptureGuards.RefuseAuditDowngradeSql);
            migrationBuilder.Sql(Sql.HistoricalDatasetCaptureGuards.RemoveSql);

            migrationBuilder.DropCheckConstraint(
                name: "historical_dataset_jobs_capture_bindings_check",
                schema: "ml",
                table: "historical_dataset_jobs");

            migrationBuilder.DropCheckConstraint(
                name: "historical_dataset_jobs_source_selection_check",
                schema: "ml",
                table: "historical_dataset_jobs");

            migrationBuilder.DropColumn(
                name: "expected_source_hash",
                schema: "ml",
                table: "historical_dataset_jobs");

            migrationBuilder.DropColumn(
                name: "source_selection_mode",
                schema: "ml",
                table: "historical_dataset_jobs");
        }
    }
}

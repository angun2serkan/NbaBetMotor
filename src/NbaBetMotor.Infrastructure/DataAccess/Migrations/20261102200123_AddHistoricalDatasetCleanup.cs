using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddHistoricalDatasetCleanup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "historical_cleanup_receipts",
                schema: "ml",
                columns: table => new
                {
                    cleanup_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    job_id = table.Column<long>(type: "bigint", nullable: false),
                    dataset_id = table.Column<long>(type: "bigint", nullable: true),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    job_ids = table.Column<long[]>(type: "bigint[]", nullable: false),
                    request_key_hashes = table.Column<string[]>(type: "text[]", nullable: false),
                    scope_fingerprint = table.Column<string>(type: "text", nullable: false),
                    counts_json = table.Column<string>(type: "jsonb", nullable: false),
                    transaction_id = table.Column<long>(type: "bigint", nullable: false),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("historical_cleanup_receipts_pkey", x => x.cleanup_id);
                    table.CheckConstraint("historical_cleanup_receipts_shape_check", "job_id > 0 AND cardinality(job_ids) > 0 AND job_id = ANY(job_ids) AND cardinality(request_key_hashes) = cardinality(job_ids) AND array_position(request_key_hashes,NULL) IS NULL AND btrim(idempotency_key) <> '' AND length(idempotency_key) <= 160 AND scope_fingerprint ~ '^[a-f0-9]{64}$' AND jsonb_typeof(counts_json) = 'object'");
                });

            migrationBuilder.CreateIndex(
                name: "historical_cleanup_receipts_idempotency_key",
                schema: "ml",
                table: "historical_cleanup_receipts",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "historical_cleanup_receipts_request_keys_idx",
                schema: "ml",
                table: "historical_cleanup_receipts",
                column: "request_key_hashes")
                .Annotation("Npgsql:IndexMethod", "gin");

            migrationBuilder.Sql(Sql.HistoricalCleanupGuards.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql.HistoricalCleanupGuards.RefuseAuditDowngradeSql);
            migrationBuilder.Sql(Sql.HistoricalCleanupGuards.RemoveSql);
            migrationBuilder.DropTable(
                name: "historical_cleanup_receipts",
                schema: "ml");
        }
    }
}

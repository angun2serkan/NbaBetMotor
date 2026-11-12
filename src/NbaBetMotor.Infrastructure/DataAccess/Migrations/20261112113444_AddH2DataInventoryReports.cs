using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddH2DataInventoryReports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "h2_data_inventory_reports",
                schema: "ml",
                columns: table => new
                {
                    report_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    payload_json = table.Column<string>(type: "text", nullable: false),
                    payload_hash = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("h2_data_inventory_reports_pkey", x => x.report_id);
                    table.CheckConstraint("h2_data_inventory_reports_hash_check", "payload_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("h2_data_inventory_reports_text_check", "length(btrim(title)) BETWEEN 1 AND 160 AND length(btrim(idempotency_key)) BETWEEN 1 AND 160");
                });

            migrationBuilder.CreateIndex(
                name: "h2_data_inventory_reports_created_idx",
                schema: "ml",
                table: "h2_data_inventory_reports",
                columns: new[] { "created_at", "report_id" });

            migrationBuilder.CreateIndex(
                name: "h2_data_inventory_reports_key_uq",
                schema: "ml",
                table: "h2_data_inventory_reports",
                column: "idempotency_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "h2_data_inventory_reports",
                schema: "ml");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddH2MinutesStudyDefinitions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "h2_minutes_test_definitions",
                schema: "ml",
                columns: table => new
                {
                    definition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    request_hash = table.Column<string>(type: "text", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    purpose = table.Column<string>(type: "text", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    card_window = table.Column<int>(type: "integer", nullable: false),
                    protocol_json = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("h2_minutes_test_definitions_pkey", x => x.definition_id);
                    table.CheckConstraint("h2_minutes_test_definitions_hash_check", "request_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("h2_minutes_test_definitions_model_check", "model IN ('ridge','random_forest','catboost','ebm')");
                    table.CheckConstraint("h2_minutes_test_definitions_text_check", "length(btrim(title)) BETWEEN 1 AND 160 AND length(btrim(purpose)) BETWEEN 1 AND 4000 AND length(btrim(idempotency_key)) BETWEEN 1 AND 160");
                    table.CheckConstraint("h2_minutes_test_definitions_window_check", "card_window IN (0,5,10,20)");
                });

            migrationBuilder.CreateTable(
                name: "h2_minutes_reports",
                schema: "ml",
                columns: table => new
                {
                    report_id = table.Column<Guid>(type: "uuid", nullable: false),
                    definition_id = table.Column<Guid>(type: "uuid", nullable: false),
                    title = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    payload_json = table.Column<string>(type: "text", nullable: false),
                    payload_hash = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("h2_minutes_reports_pkey", x => x.report_id);
                    table.CheckConstraint("h2_minutes_reports_hash_check", "payload_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("h2_minutes_reports_status_check", "status IN ('completed','partial','failed')");
                    table.CheckConstraint("h2_minutes_reports_title_check", "length(btrim(title)) BETWEEN 1 AND 160");
                    table.ForeignKey(
                        name: "h2_minutes_reports_definition_fkey",
                        column: x => x.definition_id,
                        principalSchema: "ml",
                        principalTable: "h2_minutes_test_definitions",
                        principalColumn: "definition_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "h2_minutes_reports_created_idx",
                schema: "ml",
                table: "h2_minutes_reports",
                columns: new[] { "created_at", "report_id" });

            migrationBuilder.CreateIndex(
                name: "h2_minutes_test_definitions_created_idx",
                schema: "ml",
                table: "h2_minutes_test_definitions",
                columns: new[] { "created_at", "definition_id" });

            migrationBuilder.CreateIndex(
                name: "h2_minutes_test_definitions_key_uq",
                schema: "ml",
                table: "h2_minutes_test_definitions",
                column: "idempotency_key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "h2_minutes_reports",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "h2_minutes_test_definitions",
                schema: "ml");
        }
    }
}

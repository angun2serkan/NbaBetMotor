using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

[DbContext(typeof(NbaDbContext))]
[Migration("20261116211000_EnforceH2HurdleSupport")]
public sealed class EnforceH2HurdleSupport : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE ml.h2_hurdle_rows
          ADD CONSTRAINT h2_hurdle_no_unsupported_intervals CHECK(scenario_supported OR
            (median_seconds IS NULL AND p10_seconds IS NULL AND p90_seconds IS NULL AND scenario_count=0)),
          ADD CONSTRAINT h2_hurdle_ordered_quantiles CHECK(median_seconds BETWEEN p10_seconds AND p90_seconds),
          ADD CONSTRAINT h2_hurdle_component_support CHECK(aux_supported=
            (probability IS NOT NULL AND conditional_mean IS NOT NULL));
        """);

    protected override void Down(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        ALTER TABLE ml.h2_hurdle_rows DROP CONSTRAINT h2_hurdle_no_unsupported_intervals,
          DROP CONSTRAINT h2_hurdle_ordered_quantiles,DROP CONSTRAINT h2_hurdle_component_support;
        """);
}

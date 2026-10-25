using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

[DbContext(typeof(NbaDbContext))]
[Migration("20261025190000_AddEspnDepthCharts")]
public sealed class AddEspnDepthCharts : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        ChangeProviders(migrationBuilder, "provider IN ('basketball_reference','nba','espn')");
        migrationBuilder.AddCheckConstraint("scrape_runs_provider_job_check", "scrape_runs",
            "(job_type = 'box_scores' AND provider IN ('basketball_reference','nba')) OR (job_type = 'depth_charts' AND provider IN ('basketball_reference','espn'))", "nba");
        migrationBuilder.AddCheckConstraint("scrape_runs_espn_season_check", "scrape_runs",
            "provider <> 'espn' OR season_end_year IS NOT DISTINCT FROM 2027", "nba");
        migrationBuilder.DropCheckConstraint("team_depth_chart_versions_kind_check", "team_depth_chart_versions", "nba");
        migrationBuilder.AddCheckConstraint("team_depth_chart_versions_kind_check", "team_depth_chart_versions",
            "chart_kind IN ('season_summary','current_snapshot')", "nba");
        migrationBuilder.Sql("""
            CREATE FUNCTION nba.validate_depth_chart_source_season() RETURNS trigger LANGUAGE plpgsql AS $$
            DECLARE snapshot_provider text; season_end smallint;
            BEGIN
                SELECT provider INTO snapshot_provider FROM nba.source_snapshots WHERE snapshot_id=NEW.source_snapshot_id;
                SELECT s.end_year INTO season_end FROM nba.team_seasons t JOIN nba.seasons s USING(season_id)
                    WHERE t.team_season_id=NEW.team_season_id;
                IF (snapshot_provider='espn' AND (season_end IS DISTINCT FROM 2027 OR NEW.chart_kind <> 'current_snapshot'))
                    OR (NEW.chart_kind='current_snapshot' AND snapshot_provider IS DISTINCT FROM 'espn') THEN
                    RAISE EXCEPTION 'ESPN current snapshots require a 2026-27 team and ESPN evidence.'
                        USING ERRCODE='23514', CONSTRAINT='team_depth_chart_versions_source_season_check';
                END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER team_depth_chart_versions_source_season_guard
                BEFORE INSERT OR UPDATE ON nba.team_depth_chart_versions
                FOR EACH ROW EXECUTE FUNCTION nba.validate_depth_chart_source_season();
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Source evidence and aliases cannot be safely represented by the old schema.
        migrationBuilder.Sql("""
            DO $$ BEGIN
                IF EXISTS(SELECT 1 FROM nba.scrape_runs WHERE provider='espn')
                    OR EXISTS(SELECT 1 FROM nba.source_snapshots WHERE provider='espn')
                    OR EXISTS(SELECT 1 FROM nba.player_external_ids WHERE provider='espn')
                    OR EXISTS(SELECT 1 FROM nba.team_season_external_ids WHERE provider='espn')
                    OR EXISTS(SELECT 1 FROM nba.team_depth_chart_versions WHERE chart_kind='current_snapshot') THEN
                    RAISE EXCEPTION 'Cannot remove ESPN schema while ESPN source evidence, identities or current snapshots exist.';
                END IF;
            END $$;
            """);
        migrationBuilder.Sql("""
            DROP TRIGGER team_depth_chart_versions_source_season_guard ON nba.team_depth_chart_versions;
            DROP FUNCTION nba.validate_depth_chart_source_season();
            """);
        migrationBuilder.DropCheckConstraint("scrape_runs_provider_job_check", "scrape_runs", "nba");
        migrationBuilder.DropCheckConstraint("scrape_runs_espn_season_check", "scrape_runs", "nba");
        ChangeProviders(migrationBuilder, "provider IN ('basketball_reference','nba')");
        migrationBuilder.DropCheckConstraint("team_depth_chart_versions_kind_check", "team_depth_chart_versions", "nba");
        migrationBuilder.AddCheckConstraint("team_depth_chart_versions_kind_check", "team_depth_chart_versions", "chart_kind = 'season_summary'", "nba");
    }

    private static void ChangeProviders(MigrationBuilder migrationBuilder, string sql)
    {
        foreach (var table in new[] { "scrape_runs", "source_snapshots", "player_external_ids", "team_season_external_ids" })
        {
            migrationBuilder.DropCheckConstraint(table + "_provider_check", table, "nba");
            migrationBuilder.AddCheckConstraint(table + "_provider_check", table, sql, "nba");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddNbaSourceImports : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "bref_code",
                schema: "nba",
                table: "team_seasons",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "content_type",
                schema: "nba",
                table: "source_snapshots",
                type: "text",
                nullable: false,
                defaultValue: "text/html");

            migrationBuilder.AddColumn<string>(
                name: "provider",
                schema: "nba",
                table: "source_snapshots",
                type: "text",
                nullable: false,
                defaultValue: "basketball_reference");

            migrationBuilder.AddColumn<string>(
                name: "provider",
                schema: "nba",
                table: "scrape_runs",
                type: "text",
                nullable: false,
                defaultValue: "basketball_reference");

            migrationBuilder.AddColumn<string>(
                name: "source_game_url",
                schema: "nba",
                table: "scrape_runs",
                type: "text",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "bref_player_id",
                schema: "nba",
                table: "players",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddUniqueConstraint(
                name: "source_snapshots_snapshot_provider_key",
                schema: "nba",
                table: "source_snapshots",
                columns: new[] { "snapshot_id", "provider" });

            migrationBuilder.AddUniqueConstraint(
                name: "scrape_runs_run_provider_key",
                schema: "nba",
                table: "scrape_runs",
                columns: new[] { "run_id", "provider" });

            migrationBuilder.CreateTable(
                name: "box_score_source_imports",
                schema: "nba",
                columns: table => new
                {
                    source_import_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    provider = table.Column<string>(type: "text", nullable: false),
                    external_game_id = table.Column<string>(type: "text", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: true),
                    season_id = table.Column<long>(type: "bigint", nullable: false),
                    source_snapshot_id = table.Column<long>(type: "bigint", nullable: false),
                    parsed_nba_game_json = table.Column<string>(type: "jsonb", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "pending_identity"),
                    version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("box_score_source_imports_pkey", x => x.source_import_id);
                    table.CheckConstraint("box_score_source_imports_external_id_check", "external_game_id ~ '^002[0-9]{7}$'");
                    table.CheckConstraint("box_score_source_imports_hash_check", "content_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("box_score_source_imports_provider_check", "provider = 'nba'");
                    table.CheckConstraint("box_score_source_imports_published_game_check", "status NOT IN ('published','matched') OR game_id IS NOT NULL");
                    table.CheckConstraint("box_score_source_imports_status_check", "status IN ('pending_identity','conflict','published','matched')");
                    table.CheckConstraint("box_score_source_imports_version_check", "version > 0");
                    table.ForeignKey(
                        name: "box_score_source_imports_game_season_fkey",
                        columns: x => new { x.game_id, x.season_id },
                        principalSchema: "nba",
                        principalTable: "games",
                        principalColumns: new[] { "game_id", "season_id" });
                    table.ForeignKey(
                        name: "box_score_source_imports_season_fkey",
                        column: x => x.season_id,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "season_id");
                    table.ForeignKey(
                        name: "box_score_source_imports_snapshot_provider_fkey",
                        columns: x => new { x.source_snapshot_id, x.provider },
                        principalSchema: "nba",
                        principalTable: "source_snapshots",
                        principalColumns: new[] { "snapshot_id", "provider" });
                });

            migrationBuilder.CreateTable(
                name: "game_external_ids",
                schema: "nba",
                columns: table => new
                {
                    provider = table.Column<string>(type: "text", nullable: false),
                    external_id = table.Column<string>(type: "text", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("game_external_ids_pkey", x => new { x.provider, x.external_id });
                    table.CheckConstraint("game_external_ids_external_id_check", "length(btrim(external_id)) > 0");
                    table.CheckConstraint("game_external_ids_provider_check", "provider IN ('basketball_reference','nba')");
                    table.ForeignKey(
                        name: "game_external_ids_game_id_fkey",
                        column: x => x.game_id,
                        principalSchema: "nba",
                        principalTable: "games",
                        principalColumn: "game_id");
                });

            migrationBuilder.CreateTable(
                name: "player_external_ids",
                schema: "nba",
                columns: table => new
                {
                    provider = table.Column<string>(type: "text", nullable: false),
                    external_id = table.Column<string>(type: "text", nullable: false),
                    player_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("player_external_ids_pkey", x => new { x.provider, x.external_id });
                    table.CheckConstraint("player_external_ids_external_id_check", "length(btrim(external_id)) > 0");
                    table.CheckConstraint("player_external_ids_provider_check", "provider IN ('basketball_reference','nba')");
                    table.ForeignKey(
                        name: "player_external_ids_player_id_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id");
                });

            migrationBuilder.CreateTable(
                name: "team_season_external_ids",
                schema: "nba",
                columns: table => new
                {
                    provider = table.Column<string>(type: "text", nullable: false),
                    season_id = table.Column<long>(type: "bigint", nullable: false),
                    external_id = table.Column<string>(type: "text", nullable: false),
                    team_season_id = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("team_season_external_ids_pkey", x => new { x.provider, x.season_id, x.external_id });
                    table.CheckConstraint("team_season_external_ids_external_id_check", "length(btrim(external_id)) > 0");
                    table.CheckConstraint("team_season_external_ids_provider_check", "provider IN ('basketball_reference','nba')");
                    table.ForeignKey(
                        name: "team_season_external_ids_season_team_fkey",
                        columns: x => new { x.season_id, x.team_season_id },
                        principalSchema: "nba",
                        principalTable: "team_seasons",
                        principalColumns: new[] { "season_id", "team_season_id" });
                });

            migrationBuilder.AddCheckConstraint(
                name: "source_snapshots_provider_check",
                schema: "nba",
                table: "source_snapshots",
                sql: "provider IN ('basketball_reference','nba')");

            migrationBuilder.AddCheckConstraint(
                name: "scrape_runs_provider_check",
                schema: "nba",
                table: "scrape_runs",
                sql: "provider IN ('basketball_reference','nba')");

            migrationBuilder.CreateIndex(
                name: "box_score_source_imports_game_idx",
                schema: "nba",
                table: "box_score_source_imports",
                columns: new[] { "game_id", "source_import_id" });

            migrationBuilder.CreateIndex(
                name: "box_score_source_imports_snapshot_key",
                schema: "nba",
                table: "box_score_source_imports",
                columns: new[] { "provider", "source_snapshot_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "box_score_source_imports_source_idx",
                schema: "nba",
                table: "box_score_source_imports",
                columns: new[] { "provider", "external_game_id", "source_import_id" });

            migrationBuilder.CreateIndex(
                name: "box_score_source_imports_status_idx",
                schema: "nba",
                table: "box_score_source_imports",
                columns: new[] { "status", "source_import_id" });

            migrationBuilder.CreateIndex(
                name: "game_external_ids_canonical_key",
                schema: "nba",
                table: "game_external_ids",
                columns: new[] { "provider", "game_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "player_external_ids_canonical_key",
                schema: "nba",
                table: "player_external_ids",
                columns: new[] { "provider", "player_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "team_season_external_ids_canonical_key",
                schema: "nba",
                table: "team_season_external_ids",
                columns: new[] { "provider", "season_id", "team_season_id" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "source_snapshots_run_provider_fkey",
                schema: "nba",
                table: "source_snapshots",
                columns: new[] { "run_id", "provider" },
                principalSchema: "nba",
                principalTable: "scrape_runs",
                principalColumns: new[] { "run_id", "provider" });

            migrationBuilder.Sql("""
                INSERT INTO nba.game_external_ids(provider,external_id,game_id)
                SELECT 'basketball_reference',bref_game_id,game_id FROM nba.games WHERE bref_game_id IS NOT NULL AND btrim(bref_game_id)<>'';
                INSERT INTO nba.player_external_ids(provider,external_id,player_id)
                SELECT 'basketball_reference',bref_player_id,player_id FROM nba.players WHERE bref_player_id IS NOT NULL AND btrim(bref_player_id)<>'';
                INSERT INTO nba.team_season_external_ids(provider,season_id,external_id,team_season_id)
                SELECT 'basketball_reference',season_id,bref_code,team_season_id FROM nba.team_seasons WHERE bref_code IS NOT NULL AND btrim(bref_code)<>'';

                CREATE FUNCTION nba.protect_source_import_evidence() RETURNS trigger LANGUAGE plpgsql AS $body$
                BEGIN
                    IF (NEW.provider,NEW.external_game_id,NEW.season_id,NEW.source_snapshot_id,NEW.parsed_nba_game_json,NEW.content_hash,NEW.created_at)
                        IS DISTINCT FROM (OLD.provider,OLD.external_game_id,OLD.season_id,OLD.source_snapshot_id,OLD.parsed_nba_game_json,OLD.content_hash,OLD.created_at)
                        OR (OLD.game_id IS NOT NULL AND NEW.game_id IS DISTINCT FROM OLD.game_id)
                        OR NEW.version < OLD.version
                        OR (OLD.status IN ('published','matched') AND NEW.status IS DISTINCT FROM OLD.status) THEN
                        RAISE EXCEPTION 'Source import evidence and confirmed identity are immutable' USING ERRCODE='23514';
                    END IF;
                    RETURN NEW;
                END $body$;
                CREATE TRIGGER protect_source_import_evidence BEFORE UPDATE ON nba.box_score_source_imports
                    FOR EACH ROW EXECUTE FUNCTION nba.protect_source_import_evidence();

                CREATE FUNCTION nba.sync_bref_external_identity() RETURNS trigger LANGUAGE plpgsql AS $body$
                BEGIN
                    IF TG_TABLE_NAME='games' THEN
                        IF TG_OP='UPDATE' AND OLD.bref_game_id IS NOT NULL AND NEW.bref_game_id IS DISTINCT FROM OLD.bref_game_id THEN
                            RAISE EXCEPTION 'Confirmed Basketball Reference identity is immutable' USING ERRCODE='23514';
                        END IF;
                        IF NEW.bref_game_id IS NOT NULL THEN
                            INSERT INTO nba.game_external_ids(provider,external_id,game_id) VALUES('basketball_reference',NEW.bref_game_id,NEW.game_id)
                                ON CONFLICT(provider,external_id) DO NOTHING;
                            IF NOT EXISTS(SELECT 1 FROM nba.game_external_ids WHERE provider='basketball_reference' AND external_id=NEW.bref_game_id AND game_id=NEW.game_id) THEN
                                RAISE EXCEPTION 'Basketball Reference game identity already mapped' USING ERRCODE='23505';
                            END IF;
                        END IF;
                    ELSIF TG_TABLE_NAME='players' THEN
                        IF TG_OP='UPDATE' AND OLD.bref_player_id IS NOT NULL AND NEW.bref_player_id IS DISTINCT FROM OLD.bref_player_id THEN
                            RAISE EXCEPTION 'Confirmed Basketball Reference identity is immutable' USING ERRCODE='23514';
                        END IF;
                        IF NEW.bref_player_id IS NOT NULL THEN
                            INSERT INTO nba.player_external_ids(provider,external_id,player_id) VALUES('basketball_reference',NEW.bref_player_id,NEW.player_id)
                                ON CONFLICT(provider,external_id) DO NOTHING;
                            IF NOT EXISTS(SELECT 1 FROM nba.player_external_ids WHERE provider='basketball_reference' AND external_id=NEW.bref_player_id AND player_id=NEW.player_id) THEN
                                RAISE EXCEPTION 'Basketball Reference player identity already mapped' USING ERRCODE='23505';
                            END IF;
                        END IF;
                    ELSE
                        IF TG_OP='UPDATE' AND OLD.bref_code IS NOT NULL AND NEW.bref_code IS DISTINCT FROM OLD.bref_code THEN
                            RAISE EXCEPTION 'Confirmed Basketball Reference identity is immutable' USING ERRCODE='23514';
                        END IF;
                        IF NEW.bref_code IS NOT NULL THEN
                            INSERT INTO nba.team_season_external_ids(provider,season_id,external_id,team_season_id)
                                VALUES('basketball_reference',NEW.season_id,NEW.bref_code,NEW.team_season_id)
                                ON CONFLICT(provider,season_id,external_id) DO NOTHING;
                            IF NOT EXISTS(SELECT 1 FROM nba.team_season_external_ids WHERE provider='basketball_reference' AND season_id=NEW.season_id AND external_id=NEW.bref_code AND team_season_id=NEW.team_season_id) THEN
                                RAISE EXCEPTION 'Basketball Reference team identity already mapped' USING ERRCODE='23505';
                            END IF;
                        END IF;
                    END IF;
                    RETURN NEW;
                END $body$;
                CREATE TRIGGER sync_bref_game_external_identity AFTER INSERT OR UPDATE OF bref_game_id ON nba.games
                    FOR EACH ROW EXECUTE FUNCTION nba.sync_bref_external_identity();
                CREATE TRIGGER sync_bref_player_external_identity AFTER INSERT OR UPDATE OF bref_player_id ON nba.players
                    FOR EACH ROW EXECUTE FUNCTION nba.sync_bref_external_identity();
                CREATE TRIGGER sync_bref_team_external_identity AFTER INSERT OR UPDATE OF bref_code ON nba.team_seasons
                    FOR EACH ROW EXECUTE FUNCTION nba.sync_bref_external_identity();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS(SELECT 1 FROM nba.box_score_source_imports)
                        OR EXISTS(SELECT 1 FROM nba.players WHERE bref_player_id IS NULL)
                        OR EXISTS(SELECT 1 FROM nba.team_seasons WHERE bref_code IS NULL)
                        OR EXISTS(SELECT 1 FROM nba.scrape_runs WHERE provider='nba')
                        OR EXISTS(SELECT 1 FROM nba.game_external_ids WHERE provider='nba')
                        OR EXISTS(SELECT 1 FROM nba.player_external_ids WHERE provider='nba')
                        OR EXISTS(SELECT 1 FROM nba.team_season_external_ids WHERE provider='nba') THEN
                        RAISE EXCEPTION 'Cannot remove NBA provenance or provider-only identities';
                    END IF;
                END $guard$;
                DROP TRIGGER sync_bref_game_external_identity ON nba.games;
                DROP TRIGGER sync_bref_player_external_identity ON nba.players;
                DROP TRIGGER sync_bref_team_external_identity ON nba.team_seasons;
                DROP FUNCTION nba.sync_bref_external_identity();
                DROP FUNCTION nba.protect_source_import_evidence() CASCADE;
                """);
            migrationBuilder.DropForeignKey(
                name: "source_snapshots_run_provider_fkey",
                schema: "nba",
                table: "source_snapshots");

            migrationBuilder.DropTable(
                name: "box_score_source_imports",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "game_external_ids",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "player_external_ids",
                schema: "nba");

            migrationBuilder.DropTable(
                name: "team_season_external_ids",
                schema: "nba");

            migrationBuilder.DropUniqueConstraint(
                name: "source_snapshots_snapshot_provider_key",
                schema: "nba",
                table: "source_snapshots");

            migrationBuilder.DropCheckConstraint(
                name: "source_snapshots_provider_check",
                schema: "nba",
                table: "source_snapshots");

            migrationBuilder.DropUniqueConstraint(
                name: "scrape_runs_run_provider_key",
                schema: "nba",
                table: "scrape_runs");

            migrationBuilder.DropCheckConstraint(
                name: "scrape_runs_provider_check",
                schema: "nba",
                table: "scrape_runs");

            migrationBuilder.DropColumn(
                name: "content_type",
                schema: "nba",
                table: "source_snapshots");

            migrationBuilder.DropColumn(
                name: "provider",
                schema: "nba",
                table: "source_snapshots");

            migrationBuilder.DropColumn(
                name: "provider",
                schema: "nba",
                table: "scrape_runs");

            migrationBuilder.DropColumn(
                name: "source_game_url",
                schema: "nba",
                table: "scrape_runs");

            migrationBuilder.AlterColumn<string>(
                name: "bref_code",
                schema: "nba",
                table: "team_seasons",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "bref_player_id",
                schema: "nba",
                table: "players",
                type: "text",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);
        }
    }
}

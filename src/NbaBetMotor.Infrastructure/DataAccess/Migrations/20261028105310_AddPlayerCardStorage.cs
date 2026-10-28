using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddPlayerCardStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ml");

            migrationBuilder.CreateTable(
                name: "card_calculation_profiles",
                schema: "ml",
                columns: table => new
                {
                    profile_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    kind = table.Column<string>(type: "text", nullable: false, defaultValue: "annual"),
                    version = table.Column<string>(type: "text", nullable: false),
                    calculator_version = table.Column<string>(type: "text", nullable: false),
                    numeric_contract_version = table.Column<string>(type: "text", nullable: false),
                    parameters_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    profile_hash = table.Column<string>(type: "text", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("card_calculation_profiles_pkey", x => x.profile_id);
                    table.CheckConstraint("card_calculation_profiles_calculator_version_nonempty_check", "btrim(calculator_version) <> ''");
                    table.CheckConstraint("card_calculation_profiles_kind_check", "kind IN ('annual','daily')");
                    table.CheckConstraint("card_calculation_profiles_kind_nonempty_check", "btrim(kind) <> ''");
                    table.CheckConstraint("card_calculation_profiles_parameters_json_check", "jsonb_typeof(parameters_json) = 'object'");
                    table.CheckConstraint("card_calculation_profiles_profile_hash_check", "profile_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("card_calculation_profiles_version_nonempty_check", "btrim(version) <> ''");
                    table.CheckConstraint("card_profiles_numeric_contract_version_nonempty_check", "btrim(numeric_contract_version) <> ''");
                });

            migrationBuilder.CreateTable(
                name: "card_input_snapshots",
                schema: "ml",
                columns: table => new
                {
                    snapshot_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    kind = table.Column<string>(type: "text", nullable: false, defaultValue: "annual"),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    as_of_date_exclusive = table.Column<DateOnly>(type: "date", nullable: true),
                    input_hash = table.Column<string>(type: "text", nullable: false),
                    player_ids = table.Column<long[]>(type: "bigint[]", nullable: false, defaultValueSql: "ARRAY[]::bigint[]"),
                    expected_player_ids = table.Column<long[]>(type: "bigint[]", nullable: true),
                    player_universe_version = table.Column<string>(type: "text", nullable: true),
                    game_ids = table.Column<long[]>(type: "bigint[]", nullable: false, defaultValueSql: "ARRAY[]::bigint[]"),
                    expected_game_ids = table.Column<long[]>(type: "bigint[]", nullable: true),
                    source_captured_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    source_coverage = table.Column<string>(type: "text", nullable: false, defaultValue: "unknown"),
                    quality_status = table.Column<string>(type: "text", nullable: false, defaultValue: "unknown"),
                    is_season_closed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    evidence_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "capturing")
                },
                constraints: table =>
                {
                    table.PrimaryKey("card_input_snapshots_pkey", x => x.snapshot_id);
                    table.CheckConstraint("card_input_snapshots_coverage_check", "source_coverage IN ('unknown','partial','complete')");
                    table.CheckConstraint("card_input_snapshots_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
                    table.CheckConstraint("card_input_snapshots_evidence_json_check", "jsonb_typeof(evidence_json) = 'object'");
                    table.CheckConstraint("card_input_snapshots_expected_game_ids_check", "expected_game_ids IS NULL OR (array_ndims(expected_game_ids) = 1 AND array_position(expected_game_ids, NULL) IS NULL AND 0 < ALL(expected_game_ids))");
                    table.CheckConstraint("card_input_snapshots_expected_player_ids_check", "expected_player_ids IS NULL OR (array_ndims(expected_player_ids) = 1 AND array_position(expected_player_ids, NULL) IS NULL AND 0 < ALL(expected_player_ids))");
                    table.CheckConstraint("card_input_snapshots_game_ids_check", "game_ids IS NULL OR (array_ndims(game_ids) = 1 AND array_position(game_ids, NULL) IS NULL AND 0 < ALL(game_ids))");
                    table.CheckConstraint("card_input_snapshots_input_hash_check", "input_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("card_input_snapshots_kind_check", "kind IN ('annual','daily')");
                    table.CheckConstraint("card_input_snapshots_kind_cutoff_check", "(kind = 'annual' AND as_of_date_exclusive IS NULL) OR (kind = 'daily' AND as_of_date_exclusive IS NOT NULL)");
                    table.CheckConstraint("card_input_snapshots_kind_nonempty_check", "btrim(kind) <> ''");
                    table.CheckConstraint("card_input_snapshots_player_ids_check", "player_ids IS NULL OR (array_ndims(player_ids) = 1 AND array_position(player_ids, NULL) IS NULL AND 0 < ALL(player_ids))");
                    table.CheckConstraint("card_input_snapshots_player_universe_version_nonempty_check", "player_universe_version IS NULL OR btrim(player_universe_version) <> ''");
                    table.CheckConstraint("card_input_snapshots_quality_check", "quality_status IN ('unknown','accepted','blocked')");
                    table.CheckConstraint("card_input_snapshots_quality_status_nonempty_check", "btrim(quality_status) <> ''");
                    table.CheckConstraint("card_input_snapshots_source_coverage_nonempty_check", "btrim(source_coverage) <> ''");
                    table.CheckConstraint("card_input_snapshots_status_check", "status IN ('capturing','ready')");
                    table.CheckConstraint("card_input_snapshots_status_nonempty_check", "btrim(status) <> ''");
                    table.CheckConstraint("card_input_snapshots_year_check", "season_end_year BETWEEN 2 AND 9998");
                    table.ForeignKey(
                        name: "card_input_snapshots_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "card_input_rows",
                schema: "ml",
                columns: table => new
                {
                    snapshot_id = table.Column<long>(type: "bigint", nullable: false),
                    player_id = table.Column<long>(type: "bigint", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: false),
                    game_date = table.Column<DateOnly>(type: "date", nullable: false),
                    franchise_id = table.Column<long>(type: "bigint", nullable: false),
                    team_season_id = table.Column<long>(type: "bigint", nullable: false),
                    row_hash = table.Column<string>(type: "text", nullable: false),
                    input_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    provenance_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}")
                },
                constraints: table =>
                {
                    table.PrimaryKey("card_input_rows_pkey", x => new { x.snapshot_id, x.player_id, x.game_id });
                    table.CheckConstraint("card_input_rows_input_json_check", "jsonb_typeof(input_json) = 'object'");
                    table.CheckConstraint("card_input_rows_provenance_json_check", "jsonb_typeof(provenance_json) = 'object'");
                    table.CheckConstraint("card_input_rows_row_hash_check", "row_hash ~ '^[a-f0-9]{64}$'");
                    table.ForeignKey(
                        name: "card_input_rows_franchise_fkey",
                        column: x => x.franchise_id,
                        principalSchema: "nba",
                        principalTable: "franchises",
                        principalColumn: "franchise_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_input_rows_game_fkey",
                        column: x => x.game_id,
                        principalSchema: "nba",
                        principalTable: "games",
                        principalColumn: "game_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_input_rows_player_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_input_rows_snapshot_fkey",
                        column: x => x.snapshot_id,
                        principalSchema: "ml",
                        principalTable: "card_input_snapshots",
                        principalColumn: "snapshot_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_input_rows_team_season_fkey",
                        column: x => x.team_season_id,
                        principalSchema: "nba",
                        principalTable: "team_seasons",
                        principalColumn: "team_season_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "card_publications",
                schema: "ml",
                columns: table => new
                {
                    publication_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    kind = table.Column<string>(type: "text", nullable: false, defaultValue: "annual"),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    as_of_date_exclusive = table.Column<DateOnly>(type: "date", nullable: true),
                    profile_id = table.Column<long>(type: "bigint", nullable: false),
                    snapshot_id = table.Column<long>(type: "bigint", nullable: false),
                    reference_publication_id = table.Column<long>(type: "bigint", nullable: true),
                    publication_scope = table.Column<string>(type: "text", nullable: false, defaultValue: "full"),
                    expected_player_ids = table.Column<long[]>(type: "bigint[]", nullable: false, defaultValueSql: "ARRAY[]::bigint[]"),
                    manifest_hash = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "draft"),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("card_publications_pkey", x => x.publication_id);
                    table.CheckConstraint("card_publications_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
                    table.CheckConstraint("card_publications_expected_player_ids_check", "expected_player_ids IS NULL OR (array_ndims(expected_player_ids) = 1 AND array_position(expected_player_ids, NULL) IS NULL AND 0 < ALL(expected_player_ids))");
                    table.CheckConstraint("card_publications_kind_check", "kind IN ('annual','daily')");
                    table.CheckConstraint("card_publications_kind_cutoff_check", "(kind = 'annual' AND as_of_date_exclusive IS NULL) OR (kind = 'daily' AND as_of_date_exclusive IS NOT NULL)");
                    table.CheckConstraint("card_publications_kind_nonempty_check", "btrim(kind) <> ''");
                    table.CheckConstraint("card_publications_manifest_hash_check", "manifest_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("card_publications_publication_scope_nonempty_check", "btrim(publication_scope) <> ''");
                    table.CheckConstraint("card_publications_published_at_check", "(status = 'draft' AND published_at IS NULL) OR (status = 'published' AND published_at IS NOT NULL)");
                    table.CheckConstraint("card_publications_scope_check", "publication_scope IN ('full','subset')");
                    table.CheckConstraint("card_publications_status_check", "status IN ('draft','published')");
                    table.CheckConstraint("card_publications_status_nonempty_check", "btrim(status) <> ''");
                    table.CheckConstraint("card_publications_year_check", "season_end_year BETWEEN 2 AND 9998");
                    table.ForeignKey(
                        name: "card_publications_profile_fkey",
                        column: x => x.profile_id,
                        principalSchema: "ml",
                        principalTable: "card_calculation_profiles",
                        principalColumn: "profile_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_publications_reference_publication_fkey",
                        column: x => x.reference_publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_publications_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_publications_snapshot_fkey",
                        column: x => x.snapshot_id,
                        principalSchema: "ml",
                        principalTable: "card_input_snapshots",
                        principalColumn: "snapshot_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "player_season_cards",
                schema: "ml",
                columns: table => new
                {
                    card_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    player_id = table.Column<long>(type: "bigint", nullable: false),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    snapshot_id = table.Column<long>(type: "bigint", nullable: false),
                    profile_id = table.Column<long>(type: "bigint", nullable: false),
                    input_hash = table.Column<string>(type: "text", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    result_hash = table.Column<string>(type: "text", nullable: false),
                    calculated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("player_season_cards_pkey", x => x.card_id);
                    table.CheckConstraint("player_season_cards_input_hash_check", "input_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("player_season_cards_payload_json_check", "jsonb_typeof(payload_json) = 'object'");
                    table.CheckConstraint("player_season_cards_result_hash_check", "result_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("player_season_cards_year_check", "season_end_year BETWEEN 2 AND 9998");
                    table.ForeignKey(
                        name: "player_season_cards_player_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_season_cards_profile_fkey",
                        column: x => x.profile_id,
                        principalSchema: "ml",
                        principalTable: "card_calculation_profiles",
                        principalColumn: "profile_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_season_cards_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_season_cards_snapshot_fkey",
                        column: x => x.snapshot_id,
                        principalSchema: "ml",
                        principalTable: "card_input_snapshots",
                        principalColumn: "snapshot_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "card_generation_runs",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    kind = table.Column<string>(type: "text", nullable: false, defaultValue: "annual"),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    as_of_date_exclusive = table.Column<DateOnly>(type: "date", nullable: true),
                    profile_id = table.Column<long>(type: "bigint", nullable: false),
                    snapshot_id = table.Column<long>(type: "bigint", nullable: true),
                    reference_publication_id = table.Column<long>(type: "bigint", nullable: true),
                    publication_scope = table.Column<string>(type: "text", nullable: false, defaultValue: "full"),
                    expected_player_ids = table.Column<long[]>(type: "bigint[]", nullable: false, defaultValueSql: "ARRAY[]::bigint[]"),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    logical_job_key = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "queued"),
                    readiness_status = table.Column<string>(type: "text", nullable: false, defaultValue: "unknown"),
                    parent_run_id = table.Column<long>(type: "bigint", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("card_generation_runs_pkey", x => x.run_id);
                    table.CheckConstraint("card_generation_runs_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
                    table.CheckConstraint("card_generation_runs_expected_player_ids_check", "expected_player_ids IS NULL OR (array_ndims(expected_player_ids) = 1 AND array_position(expected_player_ids, NULL) IS NULL AND 0 < ALL(expected_player_ids))");
                    table.CheckConstraint("card_generation_runs_idempotency_key_nonempty_check", "btrim(idempotency_key) <> ''");
                    table.CheckConstraint("card_generation_runs_kind_check", "kind IN ('annual','daily','historical_daily_backfill')");
                    table.CheckConstraint("card_generation_runs_kind_cutoff_check", "(kind = 'annual' AND as_of_date_exclusive IS NULL) OR (kind IN ('daily','historical_daily_backfill') AND as_of_date_exclusive IS NOT NULL)");
                    table.CheckConstraint("card_generation_runs_kind_nonempty_check", "btrim(kind) <> ''");
                    table.CheckConstraint("card_generation_runs_logical_job_key_nonempty_check", "btrim(logical_job_key) <> ''");
                    table.CheckConstraint("card_generation_runs_publication_scope_nonempty_check", "btrim(publication_scope) <> ''");
                    table.CheckConstraint("card_generation_runs_readiness_check", "readiness_status IN ('unknown','waiting_source','ready','blocked_quality')");
                    table.CheckConstraint("card_generation_runs_readiness_status_nonempty_check", "btrim(readiness_status) <> ''");
                    table.CheckConstraint("card_generation_runs_scope_check", "publication_scope IN ('full','subset')");
                    table.CheckConstraint("card_generation_runs_status_check", "status IN ('queued','capturing','running','succeeded','partial','failed','cancelled','interrupted')");
                    table.CheckConstraint("card_generation_runs_status_nonempty_check", "btrim(status) <> ''");
                    table.CheckConstraint("card_generation_runs_year_check", "season_end_year BETWEEN 2 AND 9998");
                    table.ForeignKey(
                        name: "card_generation_runs_parent_run_fkey",
                        column: x => x.parent_run_id,
                        principalSchema: "ml",
                        principalTable: "card_generation_runs",
                        principalColumn: "run_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_generation_runs_profile_fkey",
                        column: x => x.profile_id,
                        principalSchema: "ml",
                        principalTable: "card_calculation_profiles",
                        principalColumn: "profile_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_generation_runs_reference_publication_fkey",
                        column: x => x.reference_publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_generation_runs_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_generation_runs_snapshot_fkey",
                        column: x => x.snapshot_id,
                        principalSchema: "ml",
                        principalTable: "card_input_snapshots",
                        principalColumn: "snapshot_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "card_publication_heads",
                schema: "ml",
                columns: table => new
                {
                    head_key = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false, defaultValue: "annual"),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    as_of_date_exclusive = table.Column<DateOnly>(type: "date", nullable: true),
                    profile_id = table.Column<long>(type: "bigint", nullable: false),
                    publication_scope = table.Column<string>(type: "text", nullable: false, defaultValue: "full"),
                    is_current = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    publication_id = table.Column<long>(type: "bigint", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("card_publication_heads_pkey", x => x.head_key);
                    table.CheckConstraint("card_publication_heads_current_kind_check", "NOT is_current OR kind = 'daily'");
                    table.CheckConstraint("card_publication_heads_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
                    table.CheckConstraint("card_publication_heads_head_key_nonempty_check", "btrim(head_key) <> ''");
                    table.CheckConstraint("card_publication_heads_kind_check", "kind IN ('annual','daily')");
                    table.CheckConstraint("card_publication_heads_kind_cutoff_check", "(kind = 'annual' AND as_of_date_exclusive IS NULL) OR (kind = 'daily' AND as_of_date_exclusive IS NOT NULL)");
                    table.CheckConstraint("card_publication_heads_kind_nonempty_check", "btrim(kind) <> ''");
                    table.CheckConstraint("card_publication_heads_publication_scope_nonempty_check", "btrim(publication_scope) <> ''");
                    table.CheckConstraint("card_publication_heads_revision_check", "revision > 0");
                    table.CheckConstraint("card_publication_heads_scope_check", "publication_scope IN ('full','subset')");
                    table.CheckConstraint("card_publication_heads_year_check", "season_end_year BETWEEN 2 AND 9998");
                    table.ForeignKey(
                        name: "card_publication_heads_profile_fkey",
                        column: x => x.profile_id,
                        principalSchema: "ml",
                        principalTable: "card_calculation_profiles",
                        principalColumn: "profile_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_publication_heads_publication_fkey",
                        column: x => x.publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_publication_heads_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "player_season_daily_states",
                schema: "ml",
                columns: table => new
                {
                    state_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    player_id = table.Column<long>(type: "bigint", nullable: false),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    as_of_date_exclusive = table.Column<DateOnly>(type: "date", nullable: false),
                    snapshot_id = table.Column<long>(type: "bigint", nullable: false),
                    profile_id = table.Column<long>(type: "bigint", nullable: false),
                    annual_card_id = table.Column<long>(type: "bigint", nullable: true),
                    annual_dependency_hash = table.Column<string>(type: "text", nullable: false),
                    input_hash = table.Column<string>(type: "text", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    result_hash = table.Column<string>(type: "text", nullable: false),
                    calculated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("player_season_daily_states_pkey", x => x.state_id);
                    table.CheckConstraint("player_season_daily_states_annual_dependency_hash_check", "annual_dependency_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("player_season_daily_states_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
                    table.CheckConstraint("player_season_daily_states_input_hash_check", "input_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("player_season_daily_states_payload_json_check", "jsonb_typeof(payload_json) = 'object'");
                    table.CheckConstraint("player_season_daily_states_result_hash_check", "result_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("player_season_daily_states_year_check", "season_end_year BETWEEN 2 AND 9998");
                    table.ForeignKey(
                        name: "player_season_daily_states_annual_card_fkey",
                        column: x => x.annual_card_id,
                        principalSchema: "ml",
                        principalTable: "player_season_cards",
                        principalColumn: "card_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_season_daily_states_player_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_season_daily_states_profile_fkey",
                        column: x => x.profile_id,
                        principalSchema: "ml",
                        principalTable: "card_calculation_profiles",
                        principalColumn: "profile_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_season_daily_states_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_season_daily_states_snapshot_fkey",
                        column: x => x.snapshot_id,
                        principalSchema: "ml",
                        principalTable: "card_input_snapshots",
                        principalColumn: "snapshot_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "card_publication_items",
                schema: "ml",
                columns: table => new
                {
                    publication_id = table.Column<long>(type: "bigint", nullable: false),
                    player_id = table.Column<long>(type: "bigint", nullable: false),
                    annual_card_id = table.Column<long>(type: "bigint", nullable: true),
                    daily_state_id = table.Column<long>(type: "bigint", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("card_publication_items_pkey", x => new { x.publication_id, x.player_id });
                    table.CheckConstraint("card_publication_items_result_check", "(annual_card_id IS NOT NULL) <> (daily_state_id IS NOT NULL)");
                    table.ForeignKey(
                        name: "card_publication_items_annual_card_fkey",
                        column: x => x.annual_card_id,
                        principalSchema: "ml",
                        principalTable: "player_season_cards",
                        principalColumn: "card_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_publication_items_daily_state_fkey",
                        column: x => x.daily_state_id,
                        principalSchema: "ml",
                        principalTable: "player_season_daily_states",
                        principalColumn: "state_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_publication_items_player_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_publication_items_publication_fkey",
                        column: x => x.publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "card_run_items",
                schema: "ml",
                columns: table => new
                {
                    run_id = table.Column<long>(type: "bigint", nullable: false),
                    player_id = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "queued"),
                    annual_card_id = table.Column<long>(type: "bigint", nullable: true),
                    daily_state_id = table.Column<long>(type: "bigint", nullable: true),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("card_run_items_pkey", x => new { x.run_id, x.player_id });
                    table.CheckConstraint("card_run_items_result_check", "annual_card_id IS NULL OR daily_state_id IS NULL");
                    table.CheckConstraint("card_run_items_status_check", "status IN ('queued','running','succeeded','failed')");
                    table.CheckConstraint("card_run_items_status_nonempty_check", "btrim(status) <> ''");
                    table.CheckConstraint("card_run_items_success_result_check", "status <> 'succeeded' OR ((annual_card_id IS NOT NULL) <> (daily_state_id IS NOT NULL))");
                    table.ForeignKey(
                        name: "card_run_items_annual_card_fkey",
                        column: x => x.annual_card_id,
                        principalSchema: "ml",
                        principalTable: "player_season_cards",
                        principalColumn: "card_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_run_items_daily_state_fkey",
                        column: x => x.daily_state_id,
                        principalSchema: "ml",
                        principalTable: "player_season_daily_states",
                        principalColumn: "state_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_run_items_player_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "card_run_items_run_fkey",
                        column: x => x.run_id,
                        principalSchema: "ml",
                        principalTable: "card_generation_runs",
                        principalColumn: "run_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "player_profile_curve_points",
                schema: "ml",
                columns: table => new
                {
                    curve_point_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    player_id = table.Column<long>(type: "bigint", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false, defaultValue: "annual"),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    source_date = table.Column<DateOnly>(type: "date", nullable: true),
                    annual_card_id = table.Column<long>(type: "bigint", nullable: true),
                    daily_state_id = table.Column<long>(type: "bigint", nullable: true),
                    scope = table.Column<string>(type: "text", nullable: false, defaultValue: "H1"),
                    metric_key = table.Column<string>(type: "text", nullable: false),
                    window_size = table.Column<int>(type: "integer", nullable: true),
                    value_kind = table.Column<string>(type: "text", nullable: false),
                    value = table.Column<decimal>(type: "numeric", nullable: true),
                    support_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    semantic_key = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("player_profile_curve_points_pkey", x => x.curve_point_id);
                    table.CheckConstraint("player_profile_curve_points_kind_check", "kind IN ('annual','daily')");
                    table.CheckConstraint("player_profile_curve_points_kind_nonempty_check", "btrim(kind) <> ''");
                    table.CheckConstraint("player_profile_curve_points_metric_key_nonempty_check", "btrim(metric_key) <> ''");
                    table.CheckConstraint("player_profile_curve_points_owner_check", "(kind = 'annual' AND annual_card_id IS NOT NULL AND daily_state_id IS NULL) OR (kind = 'daily' AND annual_card_id IS NULL AND daily_state_id IS NOT NULL)");
                    table.CheckConstraint("player_profile_curve_points_scope_check", "scope IN ('H1','H2')");
                    table.CheckConstraint("player_profile_curve_points_scope_nonempty_check", "btrim(scope) <> ''");
                    table.CheckConstraint("player_profile_curve_points_semantic_key_nonempty_check", "btrim(semantic_key) <> ''");
                    table.CheckConstraint("player_profile_curve_points_support_json_check", "jsonb_typeof(support_json) = 'object'");
                    table.CheckConstraint("player_profile_curve_points_value_kind_nonempty_check", "btrim(value_kind) <> ''");
                    table.CheckConstraint("player_profile_curve_points_window_check", "window_size IS NULL OR window_size IN (5,10,20)");
                    table.CheckConstraint("player_profile_curve_points_year_check", "season_end_year BETWEEN 2 AND 9998");
                    table.ForeignKey(
                        name: "player_profile_curve_points_annual_card_fkey",
                        column: x => x.annual_card_id,
                        principalSchema: "ml",
                        principalTable: "player_season_cards",
                        principalColumn: "card_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_profile_curve_points_daily_state_fkey",
                        column: x => x.daily_state_id,
                        principalSchema: "ml",
                        principalTable: "player_season_daily_states",
                        principalColumn: "state_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_profile_curve_points_player_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "player_profile_curve_points_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "card_calculation_profiles_hash_key",
                schema: "ml",
                table: "card_calculation_profiles",
                column: "profile_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "card_calculation_profiles_kind_version_key",
                schema: "ml",
                table: "card_calculation_profiles",
                columns: new[] { "kind", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "card_generation_runs_active_job_key",
                schema: "ml",
                table: "card_generation_runs",
                column: "logical_job_key",
                unique: true,
                filter: "status IN ('queued','capturing','running')");

            migrationBuilder.CreateIndex(
                name: "card_generation_runs_idempotency_key",
                schema: "ml",
                table: "card_generation_runs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "card_generation_runs_snapshot_idx",
                schema: "ml",
                table: "card_generation_runs",
                column: "snapshot_id");

            migrationBuilder.CreateIndex(
                name: "card_generation_runs_status_idx",
                schema: "ml",
                table: "card_generation_runs",
                columns: new[] { "status", "run_id" });

            migrationBuilder.CreateIndex(
                name: "card_input_rows_date_idx",
                schema: "ml",
                table: "card_input_rows",
                columns: new[] { "snapshot_id", "game_date", "player_id" });

            migrationBuilder.CreateIndex(
                name: "card_input_rows_game_idx",
                schema: "ml",
                table: "card_input_rows",
                column: "game_id");

            migrationBuilder.CreateIndex(
                name: "card_input_rows_team_idx",
                schema: "ml",
                table: "card_input_rows",
                column: "team_season_id");

            migrationBuilder.CreateIndex(
                name: "card_input_snapshots_hash_key",
                schema: "ml",
                table: "card_input_snapshots",
                column: "input_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "card_input_snapshots_season_cutoff_idx",
                schema: "ml",
                table: "card_input_snapshots",
                columns: new[] { "kind", "season_end_year", "as_of_date_exclusive" });

            migrationBuilder.CreateIndex(
                name: "card_publication_heads_annual_family_key",
                schema: "ml",
                table: "card_publication_heads",
                columns: new[] { "kind", "season_end_year", "profile_id", "publication_scope" },
                unique: true,
                filter: "kind = 'annual'");

            migrationBuilder.CreateIndex(
                name: "card_publication_heads_daily_current_key",
                schema: "ml",
                table: "card_publication_heads",
                columns: new[] { "kind", "season_end_year", "profile_id", "publication_scope" },
                unique: true,
                filter: "kind = 'daily' AND is_current");

            migrationBuilder.CreateIndex(
                name: "card_publication_heads_daily_date_key",
                schema: "ml",
                table: "card_publication_heads",
                columns: new[] { "kind", "season_end_year", "as_of_date_exclusive", "profile_id", "publication_scope" },
                unique: true,
                filter: "kind = 'daily' AND NOT is_current");

            migrationBuilder.CreateIndex(
                name: "card_publication_heads_publication_idx",
                schema: "ml",
                table: "card_publication_heads",
                column: "publication_id");

            migrationBuilder.CreateIndex(
                name: "card_publication_items_annual_idx",
                schema: "ml",
                table: "card_publication_items",
                column: "annual_card_id");

            migrationBuilder.CreateIndex(
                name: "card_publication_items_daily_idx",
                schema: "ml",
                table: "card_publication_items",
                column: "daily_state_id");

            migrationBuilder.CreateIndex(
                name: "card_publications_family_idx",
                schema: "ml",
                table: "card_publications",
                columns: new[] { "kind", "season_end_year", "as_of_date_exclusive", "profile_id", "publication_scope" });

            migrationBuilder.CreateIndex(
                name: "card_publications_manifest_key",
                schema: "ml",
                table: "card_publications",
                column: "manifest_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "card_publications_snapshot_idx",
                schema: "ml",
                table: "card_publications",
                column: "snapshot_id");

            migrationBuilder.CreateIndex(
                name: "card_run_items_annual_idx",
                schema: "ml",
                table: "card_run_items",
                column: "annual_card_id");

            migrationBuilder.CreateIndex(
                name: "card_run_items_daily_idx",
                schema: "ml",
                table: "card_run_items",
                column: "daily_state_id");

            migrationBuilder.CreateIndex(
                name: "card_run_items_status_idx",
                schema: "ml",
                table: "card_run_items",
                columns: new[] { "run_id", "status" });

            migrationBuilder.CreateIndex(
                name: "player_profile_curve_points_annual_idx",
                schema: "ml",
                table: "player_profile_curve_points",
                column: "annual_card_id");

            migrationBuilder.CreateIndex(
                name: "player_profile_curve_points_daily_idx",
                schema: "ml",
                table: "player_profile_curve_points",
                column: "daily_state_id");

            migrationBuilder.CreateIndex(
                name: "player_profile_curve_points_player_date_idx",
                schema: "ml",
                table: "player_profile_curve_points",
                columns: new[] { "player_id", "kind", "season_end_year", "source_date" });

            migrationBuilder.CreateIndex(
                name: "player_profile_curve_points_semantic_key",
                schema: "ml",
                table: "player_profile_curve_points",
                column: "semantic_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "player_season_cards_profile_idx",
                schema: "ml",
                table: "player_season_cards",
                column: "profile_id");

            migrationBuilder.CreateIndex(
                name: "player_season_cards_semantic_key",
                schema: "ml",
                table: "player_season_cards",
                columns: new[] { "player_id", "season_end_year", "profile_id", "input_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "player_season_cards_snapshot_idx",
                schema: "ml",
                table: "player_season_cards",
                column: "snapshot_id");

            migrationBuilder.CreateIndex(
                name: "player_season_daily_states_annual_idx",
                schema: "ml",
                table: "player_season_daily_states",
                column: "annual_card_id");

            migrationBuilder.CreateIndex(
                name: "player_season_daily_states_semantic_key",
                schema: "ml",
                table: "player_season_daily_states",
                columns: new[] { "player_id", "season_end_year", "as_of_date_exclusive", "profile_id", "input_hash", "annual_dependency_hash" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "player_season_daily_states_snapshot_idx",
                schema: "ml",
                table: "player_season_daily_states",
                column: "snapshot_id");

            migrationBuilder.Sql(PlayerCardStorageGuards.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(PlayerCardStorageGuards.RemoveSql);

            migrationBuilder.DropTable(
                name: "card_input_rows",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "card_publication_heads",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "card_publication_items",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "card_run_items",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "player_profile_curve_points",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "card_generation_runs",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "player_season_daily_states",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "card_publications",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "player_season_cards",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "card_calculation_profiles",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "card_input_snapshots",
                schema: "ml");
        }
    }
}

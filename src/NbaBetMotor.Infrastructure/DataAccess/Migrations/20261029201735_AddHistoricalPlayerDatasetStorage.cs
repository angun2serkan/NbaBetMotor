using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddHistoricalPlayerDatasetStorage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "historical_card_sources",
                schema: "ml",
                columns: table => new
                {
                    source_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    snapshot_id = table.Column<long>(type: "bigint", nullable: false),
                    source_hash = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "capturing"),
                    game_count = table.Column<int>(type: "integer", nullable: false),
                    observation_count = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    sealed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("historical_card_sources_pkey", x => x.source_id);
                    table.CheckConstraint("historical_card_sources_counts_check", "game_count >= 0 AND observation_count >= 0");
                    table.CheckConstraint("historical_card_sources_hash_check", "source_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("historical_card_sources_seal_check", "(status = 'ready') = (sealed_at IS NOT NULL)");
                    table.CheckConstraint("historical_card_sources_status_check", "status IN ('capturing','ready')");
                    table.CheckConstraint("historical_card_sources_year_check", "season_end_year BETWEEN 1947 AND 9998");
                    table.ForeignKey(
                        name: "historical_card_sources_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_card_sources_snapshot_fkey",
                        column: x => x.snapshot_id,
                        principalSchema: "ml",
                        principalTable: "card_input_snapshots",
                        principalColumn: "snapshot_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "historical_card_source_games",
                schema: "ml",
                columns: table => new
                {
                    source_id = table.Column<long>(type: "bigint", nullable: false),
                    game_id = table.Column<long>(type: "bigint", nullable: false),
                    game_date = table.Column<DateOnly>(type: "date", nullable: false),
                    is_excluded = table.Column<bool>(type: "boolean", nullable: false),
                    roster_player_ids = table.Column<long[]>(type: "bigint[]", nullable: false),
                    row_hash = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("historical_card_source_games_pkey", x => new { x.source_id, x.game_id });
                    table.CheckConstraint("historical_card_source_games_hash_check", "row_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("historical_card_source_games_roster_check", "ml.card_storage_ids_valid(roster_player_ids, false)");
                    table.ForeignKey(
                        name: "historical_card_source_games_game_fkey",
                        column: x => x.game_id,
                        principalSchema: "nba",
                        principalTable: "games",
                        principalColumn: "game_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_card_source_games_source_fkey",
                        column: x => x.source_id,
                        principalSchema: "ml",
                        principalTable: "historical_card_sources",
                        principalColumn: "source_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "historical_player_datasets",
                schema: "ml",
                columns: table => new
                {
                    dataset_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    source_id = table.Column<long>(type: "bigint", nullable: false),
                    reference_publication_id = table.Column<long>(type: "bigint", nullable: false),
                    profile_id = table.Column<long>(type: "bigint", nullable: false),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    contract_version = table.Column<string>(type: "text", nullable: false, defaultValue: "historical-player-day-v1"),
                    dataset_hash = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "building"),
                    expected_day_count = table.Column<int>(type: "integer", nullable: false),
                    expected_player_day_count = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    published_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    manifest_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("historical_player_datasets_pkey", x => x.dataset_id);
                    table.CheckConstraint("historical_player_datasets_contract_check", "btrim(contract_version) <> ''");
                    table.CheckConstraint("historical_player_datasets_counts_check", "expected_day_count > 0 AND expected_player_day_count >= 0");
                    table.CheckConstraint("historical_player_datasets_dates_check", "from_date >= make_date(season_end_year - 1,10,1) AND to_date <= make_date(season_end_year,10,1) AND from_date <= to_date");
                    table.CheckConstraint("historical_player_datasets_hash_check", "dataset_hash ~ '^[a-f0-9]{64}$' AND (manifest_hash IS NULL OR manifest_hash ~ '^[a-f0-9]{64}$')");
                    table.CheckConstraint("historical_player_datasets_publish_check", "status <> 'published' OR (published_at IS NOT NULL AND manifest_hash IS NOT NULL)");
                    table.CheckConstraint("historical_player_datasets_status_check", "status IN ('building','published','failed')");
                    table.CheckConstraint("historical_player_datasets_year_check", "season_end_year BETWEEN 1947 AND 9998");
                    table.ForeignKey(
                        name: "historical_player_datasets_profile_fkey",
                        column: x => x.profile_id,
                        principalSchema: "ml",
                        principalTable: "card_calculation_profiles",
                        principalColumn: "profile_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_player_datasets_reference_fkey",
                        column: x => x.reference_publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_player_datasets_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_player_datasets_source_fkey",
                        column: x => x.source_id,
                        principalSchema: "ml",
                        principalTable: "historical_card_sources",
                        principalColumn: "source_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "historical_dataset_days",
                schema: "ml",
                columns: table => new
                {
                    dataset_id = table.Column<long>(type: "bigint", nullable: false),
                    as_of_date_exclusive = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "pending"),
                    expected_player_count = table.Column<int>(type: "integer", nullable: false),
                    ready_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    message = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("historical_dataset_days_pkey", x => new { x.dataset_id, x.as_of_date_exclusive });
                    table.CheckConstraint("historical_dataset_days_count_check", "expected_player_count > 0");
                    table.CheckConstraint("historical_dataset_days_ready_check", "(status = 'ready') = (ready_at IS NOT NULL)");
                    table.CheckConstraint("historical_dataset_days_status_check", "status IN ('pending','building','ready','failed')");
                    table.ForeignKey(
                        name: "historical_dataset_days_dataset_fkey",
                        column: x => x.dataset_id,
                        principalSchema: "ml",
                        principalTable: "historical_player_datasets",
                        principalColumn: "dataset_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "historical_dataset_jobs",
                schema: "ml",
                columns: table => new
                {
                    job_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    season_end_year = table.Column<short>(type: "smallint", nullable: false),
                    from_date = table.Column<DateOnly>(type: "date", nullable: false),
                    to_date = table.Column<DateOnly>(type: "date", nullable: false),
                    reference_publication_id = table.Column<long>(type: "bigint", nullable: false),
                    profile_id = table.Column<long>(type: "bigint", nullable: false),
                    source_id = table.Column<long>(type: "bigint", nullable: true),
                    dataset_id = table.Column<long>(type: "bigint", nullable: true),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    parent_job_id = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false, defaultValue: "queued"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()"),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    last_completed_date = table.Column<DateOnly>(type: "date", nullable: true),
                    error_code = table.Column<string>(type: "text", nullable: true),
                    message = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("historical_dataset_jobs_pkey", x => x.job_id);
                    table.CheckConstraint("historical_dataset_jobs_dates_check", "from_date >= make_date(season_end_year - 1,10,1) AND to_date <= make_date(season_end_year,10,1) AND from_date <= to_date AND (last_completed_date IS NULL OR last_completed_date BETWEEN from_date AND to_date)");
                    table.CheckConstraint("historical_dataset_jobs_key_check", "length(idempotency_key) BETWEEN 1 AND 160 AND btrim(idempotency_key) <> ''");
                    table.CheckConstraint("historical_dataset_jobs_status_check", "status IN ('queued','capturing','running','cancel_requested','succeeded','partial','failed','cancelled','interrupted')");
                    table.CheckConstraint("historical_dataset_jobs_success_check", "status <> 'succeeded' OR (source_id IS NOT NULL AND dataset_id IS NOT NULL AND completed_at IS NOT NULL)");
                    table.CheckConstraint("historical_dataset_jobs_year_check", "season_end_year BETWEEN 1947 AND 9998");
                    table.ForeignKey(
                        name: "historical_dataset_jobs_dataset_fkey",
                        column: x => x.dataset_id,
                        principalSchema: "ml",
                        principalTable: "historical_player_datasets",
                        principalColumn: "dataset_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_dataset_jobs_parent_fkey",
                        column: x => x.parent_job_id,
                        principalSchema: "ml",
                        principalTable: "historical_dataset_jobs",
                        principalColumn: "job_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_dataset_jobs_profile_fkey",
                        column: x => x.profile_id,
                        principalSchema: "ml",
                        principalTable: "card_calculation_profiles",
                        principalColumn: "profile_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_dataset_jobs_reference_fkey",
                        column: x => x.reference_publication_id,
                        principalSchema: "ml",
                        principalTable: "card_publications",
                        principalColumn: "publication_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_dataset_jobs_season_fkey",
                        column: x => x.season_end_year,
                        principalSchema: "nba",
                        principalTable: "seasons",
                        principalColumn: "end_year",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_dataset_jobs_source_fkey",
                        column: x => x.source_id,
                        principalSchema: "ml",
                        principalTable: "historical_card_sources",
                        principalColumn: "source_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "historical_player_days",
                schema: "ml",
                columns: table => new
                {
                    player_day_id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    dataset_id = table.Column<long>(type: "bigint", nullable: false),
                    as_of_date_exclusive = table.Column<DateOnly>(type: "date", nullable: false),
                    player_id = table.Column<long>(type: "bigint", nullable: false),
                    annual_card_id = table.Column<long>(type: "bigint", nullable: true),
                    status = table.Column<string>(type: "text", nullable: false),
                    included_player_games = table.Column<int>(type: "integer", nullable: false),
                    excluded_player_games = table.Column<int>(type: "integer", nullable: false),
                    coverage_status = table.Column<string>(type: "text", nullable: false, defaultValue: "complete"),
                    days_since_last_observation = table.Column<int>(type: "integer", nullable: true),
                    days_since_last_participation = table.Column<int>(type: "integer", nullable: true),
                    input_hash = table.Column<string>(type: "text", nullable: false),
                    result_hash = table.Column<string>(type: "text", nullable: false),
                    issues_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                    team_stints_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                    calculated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "now()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("historical_player_days_pkey", x => x.player_day_id);
                    table.CheckConstraint("historical_player_days_counts_check", "included_player_games >= 0 AND excluded_player_games >= 0 AND (days_since_last_observation IS NULL OR days_since_last_observation >= 0) AND (days_since_last_participation IS NULL OR days_since_last_participation >= 0)");
                    table.CheckConstraint("historical_player_days_coverage_check", "coverage_status IN ('complete','review_games_excluded','all_observed_games_excluded')");
                    table.CheckConstraint("historical_player_days_hashes_check", "input_hash ~ '^[a-f0-9]{64}$' AND result_hash ~ '^[a-f0-9]{64}$'");
                    table.CheckConstraint("historical_player_days_json_check", "jsonb_typeof(issues_json) = 'array' AND jsonb_typeof(team_stints_json) = 'array'");
                    table.CheckConstraint("historical_player_days_status_check", "status IN ('ready','empty_current_season','no_played_games','no_usable_history')");
                    table.ForeignKey(
                        name: "historical_player_days_annual_card_fkey",
                        column: x => x.annual_card_id,
                        principalSchema: "ml",
                        principalTable: "player_season_cards",
                        principalColumn: "card_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_player_days_day_fkey",
                        columns: x => new { x.dataset_id, x.as_of_date_exclusive },
                        principalSchema: "ml",
                        principalTable: "historical_dataset_days",
                        principalColumns: new[] { "dataset_id", "as_of_date_exclusive" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "historical_player_days_player_fkey",
                        column: x => x.player_id,
                        principalSchema: "nba",
                        principalTable: "players",
                        principalColumn: "player_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "historical_player_windows",
                schema: "ml",
                columns: table => new
                {
                    player_day_id = table.Column<long>(type: "bigint", nullable: false),
                    window_size = table.Column<short>(type: "smallint", nullable: false),
                    half_life = table.Column<short>(type: "smallint", nullable: true),
                    games_observed = table.Column<int>(type: "integer", nullable: false),
                    games_played = table.Column<int>(type: "integer", nullable: false),
                    games_participation_known = table.Column<int>(type: "integer", nullable: false),
                    first_observed_date = table.Column<DateOnly>(type: "date", nullable: true),
                    latest_observed_date = table.Column<DateOnly>(type: "date", nullable: true),
                    latest_played_date = table.Column<DateOnly>(type: "date", nullable: true),
                    played_game_ids = table.Column<long[]>(type: "bigint[]", nullable: true),
                    roster_game_ids = table.Column<long[]>(type: "bigint[]", nullable: true),
                    h2_time_share_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    h2_time_share_missing_games = table.Column<int>(type: "integer", nullable: false),
                    h2_time_share_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    h2_time_share_valid_games = table.Column<int>(type: "integer", nullable: false),
                    h2_time_share_value = table.Column<decimal>(type: "numeric", nullable: true),
                    h2_time_share_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    h2_time_share_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    h2_time_share_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    participation_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    participation_missing_games = table.Column<int>(type: "integer", nullable: false),
                    participation_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    participation_valid_games = table.Column<int>(type: "integer", nullable: false),
                    participation_value = table.Column<decimal>(type: "numeric", nullable: true),
                    participation_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    participation_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    participation_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    starter_frequency_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    starter_frequency_missing_games = table.Column<int>(type: "integer", nullable: false),
                    starter_frequency_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    starter_frequency_valid_games = table.Column<int>(type: "integer", nullable: false),
                    starter_frequency_value = table.Column<decimal>(type: "numeric", nullable: true),
                    starter_frequency_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    starter_frequency_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    starter_frequency_weighted_value = table.Column<decimal>(type: "numeric", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("historical_player_windows_pkey", x => new { x.player_day_id, x.window_size });
                    table.CheckConstraint("historical_windows_counts_check", "games_observed >= 0 AND games_played >= 0 AND games_played <= games_observed AND games_participation_known >= 0 AND games_participation_known <= games_observed AND (window_size = 0 OR (games_observed <= window_size AND games_played <= window_size))");
                    table.CheckConstraint("historical_windows_dates_check", "(games_observed = 0 AND first_observed_date IS NULL AND latest_observed_date IS NULL) OR (games_observed > 0 AND first_observed_date IS NOT NULL AND latest_observed_date IS NOT NULL AND first_observed_date <= latest_observed_date)");
                    table.CheckConstraint("historical_windows_half_life_check", "(window_size = 0 AND half_life IS NULL) OR (window_size > 0 AND half_life IS NOT NULL AND half_life = window_size)");
                    table.CheckConstraint("historical_windows_members_check", "(window_size = 0 AND played_game_ids IS NULL AND roster_game_ids IS NULL) OR (window_size > 0 AND ml.card_storage_ids_valid(played_game_ids,true) AND ml.card_storage_ids_valid(roster_game_ids,true) AND cardinality(played_game_ids) = games_played AND cardinality(roster_game_ids) = games_observed)");
                    table.CheckConstraint("historical_windows_played_date_check", "(games_played = 0 AND latest_played_date IS NULL) OR (games_played > 0 AND latest_played_date IS NOT NULL)");
                    table.CheckConstraint("historical_windows_size_check", "window_size IN (0,5,10,20)");
                    table.CheckConstraint("historical_windows_support_check", "(participation_valid_games >= 0 AND participation_missing_games >= 0) AND (starter_frequency_valid_games >= 0 AND starter_frequency_missing_games >= 0) AND (h2_time_share_valid_games >= 0 AND h2_time_share_missing_games >= 0)");
                    table.ForeignKey(
                        name: "FK_historical_player_windows_historical_player_days_player_day~",
                        column: x => x.player_day_id,
                        principalSchema: "ml",
                        principalTable: "historical_player_days",
                        principalColumn: "player_day_id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "historical_player_window_halves",
                schema: "ml",
                columns: table => new
                {
                    player_day_id = table.Column<long>(type: "bigint", nullable: false),
                    window_size = table.Column<short>(type: "smallint", nullable: false),
                    scope = table.Column<string>(type: "text", nullable: false),
                    issues_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]"),
                    ast_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_missing_games = table.Column<int>(type: "integer", nullable: false),
                    ast_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_total = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_valid_games = table.Column<int>(type: "integer", nullable: false),
                    ast_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    ast_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_tov_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_tov_missing_games = table.Column<int>(type: "integer", nullable: false),
                    ast_tov_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_tov_valid_games = table.Column<int>(type: "integer", nullable: false),
                    ast_tov_value = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_tov_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_tov_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    ast_tov_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    blk_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    blk_missing_games = table.Column<int>(type: "integer", nullable: false),
                    blk_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    blk_total = table.Column<decimal>(type: "numeric", nullable: true),
                    blk_valid_games = table.Column<int>(type: "integer", nullable: false),
                    blk_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    blk_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    blk_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    court_time_share_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    court_time_share_missing_games = table.Column<int>(type: "integer", nullable: false),
                    court_time_share_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    court_time_share_valid_games = table.Column<int>(type: "integer", nullable: false),
                    court_time_share_value = table.Column<decimal>(type: "numeric", nullable: true),
                    court_time_share_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    court_time_share_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    court_time_share_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    drb_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    drb_missing_games = table.Column<int>(type: "integer", nullable: false),
                    drb_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    drb_total = table.Column<decimal>(type: "numeric", nullable: true),
                    drb_valid_games = table.Column<int>(type: "integer", nullable: false),
                    drb_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    drb_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    drb_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    efg_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    efg_missing_games = table.Column<int>(type: "integer", nullable: false),
                    efg_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    efg_valid_games = table.Column<int>(type: "integer", nullable: false),
                    efg_value = table.Column<decimal>(type: "numeric", nullable: true),
                    efg_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    efg_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    efg_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_annual_only = table.Column<bool>(type: "boolean", nullable: false),
                    fg2_annual_reference = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_missing_reason = table.Column<string>(type: "text", nullable: true),
                    fg2_prior_attempts = table.Column<decimal>(type: "numeric", nullable: false),
                    fg2_smoothed_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_raw_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_raw_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fg2_raw_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_raw_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fg2_raw_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_raw_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_raw_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_raw_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_attempt_share_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_attempt_share_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fg2_attempt_share_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_attempt_share_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fg2_attempt_share_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_attempt_share_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_attempt_share_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2_attempt_share_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2a_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2a_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fg2a_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2a_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2a_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fg2a_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    fg2a_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2a_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2m_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2m_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fg2m_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2m_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2m_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fg2m_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    fg2m_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fg2m_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_annual_only = table.Column<bool>(type: "boolean", nullable: false),
                    fg3_annual_reference = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_missing_reason = table.Column<string>(type: "text", nullable: true),
                    fg3_prior_attempts = table.Column<decimal>(type: "numeric", nullable: false),
                    fg3_smoothed_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_raw_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_raw_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fg3_raw_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_raw_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fg3_raw_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_raw_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_raw_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_raw_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_attempt_share_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_attempt_share_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fg3_attempt_share_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_attempt_share_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fg3_attempt_share_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_attempt_share_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_attempt_share_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3_attempt_share_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3a_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3a_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fg3a_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3a_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3a_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fg3a_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    fg3a_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3a_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3m_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3m_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fg3m_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3m_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3m_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fg3m_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    fg3m_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fg3m_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fga_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    fga_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fga_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fga_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fga_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fga_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    fga_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fga_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fgm_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    fgm_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fgm_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fgm_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fgm_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fgm_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    fgm_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fgm_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_annual_only = table.Column<bool>(type: "boolean", nullable: false),
                    ft_annual_reference = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_missing_reason = table.Column<string>(type: "text", nullable: true),
                    ft_prior_attempts = table.Column<decimal>(type: "numeric", nullable: false),
                    ft_smoothed_value = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_raw_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_raw_missing_games = table.Column<int>(type: "integer", nullable: false),
                    ft_raw_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_raw_valid_games = table.Column<int>(type: "integer", nullable: false),
                    ft_raw_value = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_raw_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_raw_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_raw_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_attempt_ratio_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_attempt_ratio_missing_games = table.Column<int>(type: "integer", nullable: false),
                    ft_attempt_ratio_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_attempt_ratio_valid_games = table.Column<int>(type: "integer", nullable: false),
                    ft_attempt_ratio_value = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_attempt_ratio_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_attempt_ratio_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    ft_attempt_ratio_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    fta_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    fta_missing_games = table.Column<int>(type: "integer", nullable: false),
                    fta_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fta_total = table.Column<decimal>(type: "numeric", nullable: true),
                    fta_valid_games = table.Column<int>(type: "integer", nullable: false),
                    fta_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    fta_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    fta_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    ftm_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    ftm_missing_games = table.Column<int>(type: "integer", nullable: false),
                    ftm_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    ftm_total = table.Column<decimal>(type: "numeric", nullable: true),
                    ftm_valid_games = table.Column<int>(type: "integer", nullable: false),
                    ftm_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    ftm_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    ftm_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    minutes_played_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    minutes_played_missing_games = table.Column<int>(type: "integer", nullable: false),
                    minutes_played_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    minutes_played_total = table.Column<decimal>(type: "numeric", nullable: true),
                    minutes_played_valid_games = table.Column<int>(type: "integer", nullable: false),
                    minutes_played_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    minutes_played_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    minutes_played_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    orb_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    orb_missing_games = table.Column<int>(type: "integer", nullable: false),
                    orb_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    orb_total = table.Column<decimal>(type: "numeric", nullable: true),
                    orb_valid_games = table.Column<int>(type: "integer", nullable: false),
                    orb_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    orb_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    orb_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    pf_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    pf_missing_games = table.Column<int>(type: "integer", nullable: false),
                    pf_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    pf_total = table.Column<decimal>(type: "numeric", nullable: true),
                    pf_valid_games = table.Column<int>(type: "integer", nullable: false),
                    pf_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    pf_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    pf_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    pts_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    pts_missing_games = table.Column<int>(type: "integer", nullable: false),
                    pts_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    pts_total = table.Column<decimal>(type: "numeric", nullable: true),
                    pts_valid_games = table.Column<int>(type: "integer", nullable: false),
                    pts_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    pts_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    pts_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    roster_minutes_played_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    roster_minutes_played_missing_games = table.Column<int>(type: "integer", nullable: false),
                    roster_minutes_played_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    roster_minutes_played_total = table.Column<decimal>(type: "numeric", nullable: true),
                    roster_minutes_played_valid_games = table.Column<int>(type: "integer", nullable: false),
                    roster_minutes_played_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    roster_minutes_played_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    roster_minutes_played_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    seconds_played_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    seconds_played_missing_games = table.Column<int>(type: "integer", nullable: false),
                    seconds_played_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    seconds_played_total = table.Column<decimal>(type: "numeric", nullable: true),
                    seconds_played_valid_games = table.Column<int>(type: "integer", nullable: false),
                    seconds_played_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    seconds_played_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    seconds_played_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    stl_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    stl_missing_games = table.Column<int>(type: "integer", nullable: false),
                    stl_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    stl_total = table.Column<decimal>(type: "numeric", nullable: true),
                    stl_valid_games = table.Column<int>(type: "integer", nullable: false),
                    stl_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    stl_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    stl_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fg3a_share_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fg3a_share_missing_games = table.Column<int>(type: "integer", nullable: false),
                    team_fg3a_share_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fg3a_share_valid_games = table.Column<int>(type: "integer", nullable: false),
                    team_fg3a_share_value = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fg3a_share_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fg3a_share_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fg3a_share_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fga_share_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fga_share_missing_games = table.Column<int>(type: "integer", nullable: false),
                    team_fga_share_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fga_share_valid_games = table.Column<int>(type: "integer", nullable: false),
                    team_fga_share_value = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fga_share_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fga_share_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fga_share_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fta_share_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fta_share_missing_games = table.Column<int>(type: "integer", nullable: false),
                    team_fta_share_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fta_share_valid_games = table.Column<int>(type: "integer", nullable: false),
                    team_fta_share_value = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fta_share_weighted_denominator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fta_share_weighted_numerator = table.Column<decimal>(type: "numeric", nullable: true),
                    team_fta_share_weighted_value = table.Column<decimal>(type: "numeric", nullable: true),
                    tov_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    tov_missing_games = table.Column<int>(type: "integer", nullable: false),
                    tov_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    tov_total = table.Column<decimal>(type: "numeric", nullable: true),
                    tov_valid_games = table.Column<int>(type: "integer", nullable: false),
                    tov_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    tov_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    tov_weighted_total = table.Column<decimal>(type: "numeric", nullable: true),
                    trb_effective_games = table.Column<decimal>(type: "numeric", nullable: true),
                    trb_missing_games = table.Column<int>(type: "integer", nullable: false),
                    trb_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    trb_total = table.Column<decimal>(type: "numeric", nullable: true),
                    trb_valid_games = table.Column<int>(type: "integer", nullable: false),
                    trb_weight_sum = table.Column<decimal>(type: "numeric", nullable: false),
                    trb_weighted_per_game = table.Column<decimal>(type: "numeric", nullable: true),
                    trb_weighted_total = table.Column<decimal>(type: "numeric", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("historical_player_window_halves_pkey", x => new { x.player_day_id, x.window_size, x.scope });
                    table.CheckConstraint("historical_window_halves_issues_check", "jsonb_typeof(issues_json) = 'array'");
                    table.CheckConstraint("historical_window_halves_prior_check", "ft_prior_attempts = 20 AND fg2_prior_attempts = 20 AND fg3_prior_attempts = 20");
                    table.CheckConstraint("historical_window_halves_scope_check", "scope IN ('H1','H2')");
                    table.CheckConstraint("historical_window_halves_support_check", "(fg2_attempt_share_valid_games >= 0 AND fg2_attempt_share_missing_games >= 0) AND (fg3_attempt_share_valid_games >= 0 AND fg3_attempt_share_missing_games >= 0) AND (ft_attempt_ratio_valid_games >= 0 AND ft_attempt_ratio_missing_games >= 0) AND (efg_valid_games >= 0 AND efg_missing_games >= 0) AND (ast_tov_valid_games >= 0 AND ast_tov_missing_games >= 0) AND (court_time_share_valid_games >= 0 AND court_time_share_missing_games >= 0) AND (team_fga_share_valid_games >= 0 AND team_fga_share_missing_games >= 0) AND (team_fta_share_valid_games >= 0 AND team_fta_share_missing_games >= 0) AND (team_fg3a_share_valid_games >= 0 AND team_fg3a_share_missing_games >= 0) AND (ft_raw_valid_games >= 0 AND ft_raw_missing_games >= 0) AND (fg2_raw_valid_games >= 0 AND fg2_raw_missing_games >= 0) AND (fg3_raw_valid_games >= 0 AND fg3_raw_missing_games >= 0) AND (seconds_played_valid_games >= 0 AND seconds_played_missing_games >= 0 AND seconds_played_weight_sum >= 0 AND seconds_played_effective_games >= 0) AND (minutes_played_valid_games >= 0 AND minutes_played_missing_games >= 0 AND minutes_played_weight_sum >= 0 AND minutes_played_effective_games >= 0) AND (fgm_valid_games >= 0 AND fgm_missing_games >= 0 AND fgm_weight_sum >= 0 AND fgm_effective_games >= 0) AND (fga_valid_games >= 0 AND fga_missing_games >= 0 AND fga_weight_sum >= 0 AND fga_effective_games >= 0) AND (fg2m_valid_games >= 0 AND fg2m_missing_games >= 0 AND fg2m_weight_sum >= 0 AND fg2m_effective_games >= 0) AND (fg2a_valid_games >= 0 AND fg2a_missing_games >= 0 AND fg2a_weight_sum >= 0 AND fg2a_effective_games >= 0) AND (fg3m_valid_games >= 0 AND fg3m_missing_games >= 0 AND fg3m_weight_sum >= 0 AND fg3m_effective_games >= 0) AND (fg3a_valid_games >= 0 AND fg3a_missing_games >= 0 AND fg3a_weight_sum >= 0 AND fg3a_effective_games >= 0) AND (ftm_valid_games >= 0 AND ftm_missing_games >= 0 AND ftm_weight_sum >= 0 AND ftm_effective_games >= 0) AND (fta_valid_games >= 0 AND fta_missing_games >= 0 AND fta_weight_sum >= 0 AND fta_effective_games >= 0) AND (orb_valid_games >= 0 AND orb_missing_games >= 0 AND orb_weight_sum >= 0 AND orb_effective_games >= 0) AND (drb_valid_games >= 0 AND drb_missing_games >= 0 AND drb_weight_sum >= 0 AND drb_effective_games >= 0) AND (trb_valid_games >= 0 AND trb_missing_games >= 0 AND trb_weight_sum >= 0 AND trb_effective_games >= 0) AND (ast_valid_games >= 0 AND ast_missing_games >= 0 AND ast_weight_sum >= 0 AND ast_effective_games >= 0) AND (stl_valid_games >= 0 AND stl_missing_games >= 0 AND stl_weight_sum >= 0 AND stl_effective_games >= 0) AND (blk_valid_games >= 0 AND blk_missing_games >= 0 AND blk_weight_sum >= 0 AND blk_effective_games >= 0) AND (tov_valid_games >= 0 AND tov_missing_games >= 0 AND tov_weight_sum >= 0 AND tov_effective_games >= 0) AND (pf_valid_games >= 0 AND pf_missing_games >= 0 AND pf_weight_sum >= 0 AND pf_effective_games >= 0) AND (pts_valid_games >= 0 AND pts_missing_games >= 0 AND pts_weight_sum >= 0 AND pts_effective_games >= 0) AND (roster_minutes_played_valid_games >= 0 AND roster_minutes_played_missing_games >= 0 AND roster_minutes_played_weight_sum >= 0 AND roster_minutes_played_effective_games >= 0)");
                    table.ForeignKey(
                        name: "FK_historical_player_window_halves_historical_player_windows_p~",
                        columns: x => new { x.player_day_id, x.window_size },
                        principalSchema: "ml",
                        principalTable: "historical_player_windows",
                        principalColumns: new[] { "player_day_id", "window_size" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "historical_card_source_games_date_idx",
                schema: "ml",
                table: "historical_card_source_games",
                columns: new[] { "source_id", "game_date", "game_id" });

            migrationBuilder.CreateIndex(
                name: "historical_card_source_games_game_idx",
                schema: "ml",
                table: "historical_card_source_games",
                column: "game_id");

            migrationBuilder.CreateIndex(
                name: "historical_card_sources_hash_key",
                schema: "ml",
                table: "historical_card_sources",
                column: "source_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "historical_card_sources_season_idx",
                schema: "ml",
                table: "historical_card_sources",
                columns: new[] { "season_end_year", "created_at" });

            migrationBuilder.CreateIndex(
                name: "historical_card_sources_snapshot_idx",
                schema: "ml",
                table: "historical_card_sources",
                column: "snapshot_id");

            migrationBuilder.CreateIndex(
                name: "historical_dataset_days_status_idx",
                schema: "ml",
                table: "historical_dataset_days",
                columns: new[] { "dataset_id", "status", "as_of_date_exclusive" });

            migrationBuilder.CreateIndex(
                name: "historical_dataset_jobs_dataset_idx",
                schema: "ml",
                table: "historical_dataset_jobs",
                column: "dataset_id");

            migrationBuilder.CreateIndex(
                name: "historical_dataset_jobs_idempotency_key",
                schema: "ml",
                table: "historical_dataset_jobs",
                column: "idempotency_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "historical_dataset_jobs_parent_idx",
                schema: "ml",
                table: "historical_dataset_jobs",
                column: "parent_job_id");

            migrationBuilder.CreateIndex(
                name: "historical_dataset_jobs_profile_idx",
                schema: "ml",
                table: "historical_dataset_jobs",
                column: "profile_id");

            migrationBuilder.CreateIndex(
                name: "historical_dataset_jobs_reference_idx",
                schema: "ml",
                table: "historical_dataset_jobs",
                column: "reference_publication_id");

            migrationBuilder.CreateIndex(
                name: "historical_dataset_jobs_source_idx",
                schema: "ml",
                table: "historical_dataset_jobs",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "historical_dataset_jobs_status_idx",
                schema: "ml",
                table: "historical_dataset_jobs",
                columns: new[] { "status", "job_id" });

            migrationBuilder.CreateIndex(
                name: "historical_player_datasets_hash_key",
                schema: "ml",
                table: "historical_player_datasets",
                column: "dataset_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "historical_player_datasets_profile_idx",
                schema: "ml",
                table: "historical_player_datasets",
                column: "profile_id");

            migrationBuilder.CreateIndex(
                name: "historical_player_datasets_reference_idx",
                schema: "ml",
                table: "historical_player_datasets",
                column: "reference_publication_id");

            migrationBuilder.CreateIndex(
                name: "historical_player_datasets_season_idx",
                schema: "ml",
                table: "historical_player_datasets",
                columns: new[] { "season_end_year", "created_at" });

            migrationBuilder.CreateIndex(
                name: "historical_player_datasets_source_idx",
                schema: "ml",
                table: "historical_player_datasets",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "historical_player_days_annual_idx",
                schema: "ml",
                table: "historical_player_days",
                column: "annual_card_id");

            migrationBuilder.CreateIndex(
                name: "historical_player_days_identity_key",
                schema: "ml",
                table: "historical_player_days",
                columns: new[] { "dataset_id", "as_of_date_exclusive", "player_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "historical_player_days_player_idx",
                schema: "ml",
                table: "historical_player_days",
                columns: new[] { "player_id", "dataset_id", "as_of_date_exclusive" });
            migrationBuilder.Sql(Sql.HistoricalDatasetSourceGuards.InstallSql);
            migrationBuilder.Sql(Sql.HistoricalDatasetStateGuards.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS(SELECT 1 FROM ml.historical_card_sources)
                       OR EXISTS(SELECT 1 FROM ml.historical_dataset_jobs)
                       OR EXISTS(SELECT 1 FROM ml.historical_player_datasets) THEN
                        RAISE EXCEPTION 'Cannot remove historical dataset storage while source, dataset or job audit exists';
                    END IF;
                END $guard$;
                """);
            migrationBuilder.Sql(Sql.HistoricalDatasetStateGuards.RemoveSql);
            migrationBuilder.Sql(Sql.HistoricalDatasetSourceGuards.RemoveSql);
            migrationBuilder.DropTable(
                name: "historical_card_source_games",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "historical_dataset_jobs",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "historical_player_window_halves",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "historical_player_windows",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "historical_player_days",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "historical_dataset_days",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "historical_player_datasets",
                schema: "ml");

            migrationBuilder.DropTable(
                name: "historical_card_sources",
                schema: "ml");
        }
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class HistoricalCardSourceRecordConfiguration : IEntityTypeConfiguration<HistoricalCardSourceRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalCardSourceRecord> b)
    {
        b.ToTable("historical_card_sources", "ml", t =>
        {
            t.HasCheckConstraint("historical_card_sources_year_check", "season_end_year BETWEEN 1947 AND 9998");
            t.HasCheckConstraint("historical_card_sources_hash_check", "source_hash ~ '^[a-f0-9]{64}$'");
            t.HasCheckConstraint("historical_card_sources_status_check", "status IN ('capturing','ready')");
            t.HasCheckConstraint("historical_card_sources_counts_check", "game_count >= 0 AND observation_count >= 0");
            t.HasCheckConstraint("historical_card_sources_seal_check", "(status = 'ready') = (sealed_at IS NOT NULL)");
            t.HasCheckConstraint("historical_card_sources_exclusion_policy_check", "exclusion_policy IN ('retain_review_rosters_v1','exclude_review_games_v2')");
        });
        b.HasKey(x => x.SourceId).HasName("historical_card_sources_pkey");
        b.Property(x => x.SourceId).HasColumnName("source_id").UseIdentityAlwaysColumn();
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        b.Property(x => x.SnapshotId).HasColumnName("snapshot_id");
        b.Property(x => x.SourceHash).HasColumnName("source_hash").IsRequired();
        b.Property(x => x.ExclusionPolicy).HasColumnName("exclusion_policy").IsRequired().HasDefaultValue("retain_review_rosters_v1");
        b.Property(x => x.Status).HasColumnName("status").IsRequired().HasDefaultValue("capturing");
        b.Property(x => x.GameCount).HasColumnName("game_count");
        b.Property(x => x.ObservationCount).HasColumnName("observation_count");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        b.Property(x => x.SealedAt).HasColumnName("sealed_at");
        b.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_card_sources_season_fkey");
        b.HasOne<CardInputSnapshotRecord>().WithMany().HasForeignKey(x => x.SnapshotId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_card_sources_snapshot_fkey");
        b.HasIndex(x => x.SourceHash).IsUnique().HasDatabaseName("historical_card_sources_hash_key");
        b.HasIndex(x => x.SnapshotId).HasDatabaseName("historical_card_sources_snapshot_idx");
        b.HasIndex(x => new { x.SeasonEndYear, x.CreatedAt }).HasDatabaseName("historical_card_sources_season_idx");
    }
}

internal sealed class HistoricalCardSourceGameRecordConfiguration : IEntityTypeConfiguration<HistoricalCardSourceGameRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalCardSourceGameRecord> b)
    {
        b.ToTable("historical_card_source_games", "ml", t =>
        {
            t.HasCheckConstraint("historical_card_source_games_hash_check", "row_hash ~ '^[a-f0-9]{64}$'");
            t.HasCheckConstraint("historical_card_source_games_roster_check", "ml.card_storage_ids_valid(roster_player_ids, is_excluded)");
        });
        b.HasKey(x => new { x.SourceId, x.GameId }).HasName("historical_card_source_games_pkey");
        b.Property(x => x.SourceId).HasColumnName("source_id").ValueGeneratedNever();
        b.Property(x => x.GameId).HasColumnName("game_id").ValueGeneratedNever();
        b.Property(x => x.GameDate).HasColumnName("game_date");
        b.Property(x => x.IsExcluded).HasColumnName("is_excluded");
        b.Property(x => x.RosterPlayerIds).HasColumnName("roster_player_ids").HasColumnType("bigint[]").IsRequired();
        b.Property(x => x.RowHash).HasColumnName("row_hash").IsRequired();
        b.HasOne<HistoricalCardSourceRecord>().WithMany().HasForeignKey(x => x.SourceId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_card_source_games_source_fkey");
        b.HasOne<Game>().WithMany().HasForeignKey(x => x.GameId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_card_source_games_game_fkey");
        b.HasIndex(x => new { x.SourceId, x.GameDate, x.GameId }).HasDatabaseName("historical_card_source_games_date_idx");
        b.HasIndex(x => x.GameId).HasDatabaseName("historical_card_source_games_game_idx");
    }
}

internal sealed class HistoricalPlayerDatasetRecordConfiguration : IEntityTypeConfiguration<HistoricalPlayerDatasetRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalPlayerDatasetRecord> b)
    {
        b.ToTable("historical_player_datasets", "ml", t =>
        {
            t.HasCheckConstraint("historical_player_datasets_year_check", "season_end_year BETWEEN 1947 AND 9998");
            t.HasCheckConstraint("historical_player_datasets_dates_check", "from_date >= make_date(season_end_year - 1,10,1) AND to_date <= make_date(season_end_year,10,1) AND from_date <= to_date");
            t.HasCheckConstraint("historical_player_datasets_contract_check", "btrim(contract_version) <> ''");
            t.HasCheckConstraint("historical_player_datasets_hash_check", "dataset_hash ~ '^[a-f0-9]{64}$' AND (manifest_hash IS NULL OR manifest_hash ~ '^[a-f0-9]{64}$')");
            t.HasCheckConstraint("historical_player_datasets_status_check", "status IN ('building','published','failed','deleting')");
            t.HasCheckConstraint("historical_player_datasets_cleanup_check", "(status = 'deleting') = (cleanup_job_id IS NOT NULL)");
            t.HasCheckConstraint("historical_player_datasets_counts_check", "expected_day_count > 0 AND expected_player_day_count >= 0");
            t.HasCheckConstraint("historical_player_datasets_publish_check", "status <> 'published' OR (published_at IS NOT NULL AND manifest_hash IS NOT NULL)");
        });
        b.HasKey(x => x.DatasetId).HasName("historical_player_datasets_pkey");
        b.Property(x => x.DatasetId).HasColumnName("dataset_id").UseIdentityAlwaysColumn();
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.ReferencePublicationId).HasColumnName("reference_publication_id");
        b.Property(x => x.ProfileId).HasColumnName("profile_id");
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        b.Property(x => x.FromDate).HasColumnName("from_date");
        b.Property(x => x.ToDate).HasColumnName("to_date");
        b.Property(x => x.ContractVersion).HasColumnName("contract_version").IsRequired().HasDefaultValue("historical-player-day-v1");
        b.Property(x => x.DatasetHash).HasColumnName("dataset_hash").IsRequired();
        b.Property(x => x.Status).HasColumnName("status").IsRequired().HasDefaultValue("building");
        b.Property(x => x.CleanupJobId).HasColumnName("cleanup_job_id");
        b.Property(x => x.ExpectedDayCount).HasColumnName("expected_day_count");
        b.Property(x => x.ExpectedPlayerDayCount).HasColumnName("expected_player_day_count");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        b.Property(x => x.PublishedAt).HasColumnName("published_at");
        b.Property(x => x.ManifestHash).HasColumnName("manifest_hash");
        b.HasOne<HistoricalCardSourceRecord>().WithMany().HasForeignKey(x => x.SourceId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_player_datasets_source_fkey");
        b.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.ReferencePublicationId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_player_datasets_reference_fkey");
        b.HasOne<CardProfileRecord>().WithMany().HasForeignKey(x => x.ProfileId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_player_datasets_profile_fkey");
        b.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_player_datasets_season_fkey");
        b.HasIndex(x => x.DatasetHash).IsUnique().HasDatabaseName("historical_player_datasets_hash_key");
        b.HasIndex(x => new { x.SeasonEndYear, x.CreatedAt }).HasDatabaseName("historical_player_datasets_season_idx");
        b.HasIndex(x => x.SourceId).HasDatabaseName("historical_player_datasets_source_idx");
        b.HasIndex(x => x.ReferencePublicationId).HasDatabaseName("historical_player_datasets_reference_idx");
        b.HasIndex(x => x.ProfileId).HasDatabaseName("historical_player_datasets_profile_idx");
    }
}

internal sealed class HistoricalDatasetDayRecordConfiguration : IEntityTypeConfiguration<HistoricalDatasetDayRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalDatasetDayRecord> b)
    {
        b.ToTable("historical_dataset_days", "ml", t =>
        {
            t.HasCheckConstraint("historical_dataset_days_status_check", "status IN ('pending','building','ready','failed')");
            t.HasCheckConstraint("historical_dataset_days_count_check", "expected_player_count > 0");
            t.HasCheckConstraint("historical_dataset_days_ready_check", "(status = 'ready') = (ready_at IS NOT NULL)");
        });
        b.HasKey(x => new { x.DatasetId, x.AsOfDateExclusive }).HasName("historical_dataset_days_pkey");
        b.Property(x => x.DatasetId).HasColumnName("dataset_id").ValueGeneratedNever();
        b.Property(x => x.AsOfDateExclusive).HasColumnName("as_of_date_exclusive");
        b.Property(x => x.Status).HasColumnName("status").IsRequired().HasDefaultValue("pending");
        b.Property(x => x.ExpectedPlayerCount).HasColumnName("expected_player_count");
        b.Property(x => x.ReadyAt).HasColumnName("ready_at");
        b.Property(x => x.ErrorCode).HasColumnName("error_code");
        b.Property(x => x.Message).HasColumnName("message");
        b.HasOne<HistoricalPlayerDatasetRecord>().WithMany().HasForeignKey(x => x.DatasetId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_dataset_days_dataset_fkey");
        b.HasIndex(x => new { x.DatasetId, x.Status, x.AsOfDateExclusive }).HasDatabaseName("historical_dataset_days_status_idx");
    }
}

internal sealed class HistoricalPlayerDayRecordConfiguration : IEntityTypeConfiguration<HistoricalPlayerDayRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalPlayerDayRecord> b)
    {
        b.ToTable("historical_player_days", "ml", t =>
        {
            t.HasCheckConstraint("historical_player_days_status_check", "status IN ('ready','empty_current_season','no_played_games','no_usable_history')");
            t.HasCheckConstraint("historical_player_days_coverage_check", "coverage_status IN ('complete','review_games_excluded','all_observed_games_excluded')");
            t.HasCheckConstraint("historical_player_days_counts_check", "included_player_games >= 0 AND excluded_player_games >= 0 AND (days_since_last_observation IS NULL OR days_since_last_observation >= 0) AND (days_since_last_participation IS NULL OR days_since_last_participation >= 0)");
            t.HasCheckConstraint("historical_player_days_hashes_check", "input_hash ~ '^[a-f0-9]{64}$' AND result_hash ~ '^[a-f0-9]{64}$'");
            t.HasCheckConstraint("historical_player_days_json_check", "jsonb_typeof(issues_json) = 'array' AND jsonb_typeof(team_stints_json) = 'array'");
        });
        b.HasKey(x => x.PlayerDayId).HasName("historical_player_days_pkey");
        b.Property(x => x.PlayerDayId).HasColumnName("player_day_id").UseIdentityAlwaysColumn();
        b.Property(x => x.DatasetId).HasColumnName("dataset_id");
        b.Property(x => x.AsOfDateExclusive).HasColumnName("as_of_date_exclusive");
        b.Property(x => x.PlayerId).HasColumnName("player_id");
        b.Property(x => x.AnnualCardId).HasColumnName("annual_card_id");
        b.Property(x => x.Status).HasColumnName("status").IsRequired();
        b.Property(x => x.IncludedPlayerGames).HasColumnName("included_player_games");
        b.Property(x => x.ExcludedPlayerGames).HasColumnName("excluded_player_games");
        b.Property(x => x.CoverageStatus).HasColumnName("coverage_status").IsRequired().HasDefaultValue("complete");
        b.Property(x => x.DaysSinceLastObservation).HasColumnName("days_since_last_observation");
        b.Property(x => x.DaysSinceLastParticipation).HasColumnName("days_since_last_participation");
        b.Property(x => x.InputHash).HasColumnName("input_hash").IsRequired();
        b.Property(x => x.ResultHash).HasColumnName("result_hash").IsRequired();
        b.Property(x => x.IssuesJson).HasColumnName("issues_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("[]");
        b.Property(x => x.TeamStintsJson).HasColumnName("team_stints_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("[]");
        b.Property(x => x.CalculatedAt).HasColumnName("calculated_at").HasDefaultValueSql("now()");
        b.HasOne<HistoricalDatasetDayRecord>().WithMany().HasForeignKey(x => new { x.DatasetId, x.AsOfDateExclusive })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_player_days_day_fkey");
        b.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_player_days_player_fkey");
        b.HasOne<PlayerSeasonCardRecord>().WithMany().HasForeignKey(x => x.AnnualCardId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_player_days_annual_card_fkey");
        b.HasIndex(x => new { x.DatasetId, x.AsOfDateExclusive, x.PlayerId }).IsUnique().HasDatabaseName("historical_player_days_identity_key");
        b.HasIndex(x => new { x.PlayerId, x.DatasetId, x.AsOfDateExclusive }).HasDatabaseName("historical_player_days_player_idx");
        b.HasIndex(x => x.AnnualCardId).HasDatabaseName("historical_player_days_annual_idx");
    }
}

internal sealed class HistoricalDatasetJobRecordConfiguration : IEntityTypeConfiguration<HistoricalDatasetJobRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalDatasetJobRecord> b)
    {
        b.ToTable("historical_dataset_jobs", "ml", t =>
        {
            t.HasCheckConstraint("historical_dataset_jobs_year_check", "season_end_year BETWEEN 1947 AND 9998");
            t.HasCheckConstraint("historical_dataset_jobs_dates_check", "from_date >= make_date(season_end_year - 1,10,1) AND to_date <= make_date(season_end_year,10,1) AND from_date <= to_date AND (last_completed_date IS NULL OR last_completed_date BETWEEN from_date AND to_date)");
            t.HasCheckConstraint("historical_dataset_jobs_status_check", "status IN ('queued','capturing','running','cancel_requested','prepared','succeeded','partial','failed','cancelled','interrupted')");
            t.HasCheckConstraint("historical_dataset_jobs_key_check", "length(idempotency_key) BETWEEN 1 AND 160 AND btrim(idempotency_key) <> ''");
            t.HasCheckConstraint("historical_dataset_jobs_success_check", "status <> 'succeeded' OR (source_id IS NOT NULL AND dataset_id IS NOT NULL AND completed_at IS NOT NULL)");
            t.HasCheckConstraint("historical_dataset_jobs_prepared_check", "status <> 'prepared' OR (source_id IS NOT NULL AND dataset_id IS NOT NULL AND completed_at IS NOT NULL AND last_completed_date IS NOT NULL)");
            t.HasCheckConstraint("historical_dataset_jobs_source_selection_check", "(source_selection_mode = 'frozen' AND expected_source_hash IS NULL) OR (source_selection_mode = 'capture_expected' AND expected_source_hash IS NOT NULL AND expected_source_hash ~ '^[a-f0-9]{64}$')");
            t.HasCheckConstraint("historical_dataset_jobs_capture_bindings_check", "source_selection_mode <> 'capture_expected' OR ((source_id IS NULL) = (dataset_id IS NULL) AND (status NOT IN ('running','prepared','succeeded') OR (source_id IS NOT NULL AND dataset_id IS NOT NULL)))");
        });
        b.HasKey(x => x.JobId).HasName("historical_dataset_jobs_pkey");
        b.Property(x => x.JobId).HasColumnName("job_id").UseIdentityAlwaysColumn();
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        b.Property(x => x.FromDate).HasColumnName("from_date");
        b.Property(x => x.ToDate).HasColumnName("to_date");
        b.Property(x => x.ReferencePublicationId).HasColumnName("reference_publication_id");
        b.Property(x => x.ProfileId).HasColumnName("profile_id");
        b.Property(x => x.SourceId).HasColumnName("source_id");
        b.Property(x => x.DatasetId).HasColumnName("dataset_id");
        b.Property(x => x.SourceSelectionMode).HasColumnName("source_selection_mode").IsRequired().HasDefaultValue("frozen");
        b.Property(x => x.ExpectedSourceHash).HasColumnName("expected_source_hash");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").IsRequired();
        b.Property(x => x.ParentJobId).HasColumnName("parent_job_id");
        b.Property(x => x.Status).HasColumnName("status").IsRequired().HasDefaultValue("queued");
        b.Property(x => x.CreatedAt).HasColumnName("created_at").HasDefaultValueSql("now()");
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.LastCompletedDate).HasColumnName("last_completed_date");
        b.Property(x => x.ErrorCode).HasColumnName("error_code");
        b.Property(x => x.Message).HasColumnName("message");
        b.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_dataset_jobs_season_fkey");
        b.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.ReferencePublicationId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_dataset_jobs_reference_fkey");
        b.HasOne<CardProfileRecord>().WithMany().HasForeignKey(x => x.ProfileId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_dataset_jobs_profile_fkey");
        b.HasOne<HistoricalCardSourceRecord>().WithMany().HasForeignKey(x => x.SourceId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_dataset_jobs_source_fkey");
        b.HasOne<HistoricalPlayerDatasetRecord>().WithMany().HasForeignKey(x => x.DatasetId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_dataset_jobs_dataset_fkey");
        b.HasOne<HistoricalDatasetJobRecord>().WithMany().HasForeignKey(x => x.ParentJobId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("historical_dataset_jobs_parent_fkey");
        b.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName("historical_dataset_jobs_idempotency_key");
        b.HasIndex(x => new { x.Status, x.JobId }).HasDatabaseName("historical_dataset_jobs_status_idx");
        b.HasIndex(x => x.DatasetId).HasDatabaseName("historical_dataset_jobs_dataset_idx");
        b.HasIndex(x => x.SourceId).HasDatabaseName("historical_dataset_jobs_source_idx");
        b.HasIndex(x => x.ParentJobId).HasDatabaseName("historical_dataset_jobs_parent_idx");
        b.HasIndex(x => x.ReferencePublicationId).HasDatabaseName("historical_dataset_jobs_reference_idx");
        b.HasIndex(x => x.ProfileId).HasDatabaseName("historical_dataset_jobs_profile_idx");
    }
}

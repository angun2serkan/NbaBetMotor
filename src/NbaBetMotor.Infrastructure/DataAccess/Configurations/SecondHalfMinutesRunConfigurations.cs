using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.Models;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class SecondHalfMinutesRunRecordConfiguration : IEntityTypeConfiguration<SecondHalfMinutesRunRecord>
{
    public void Configure(EntityTypeBuilder<SecondHalfMinutesRunRecord> b)
    {
        b.ToTable("second_half_minutes_runs", "ml", t =>
        {
            t.HasCheckConstraint("second_half_minutes_runs_key_check", "length(idempotency_key) BETWEEN 1 AND 160 AND btrim(idempotency_key) <> ''");
            t.HasCheckConstraint("second_half_minutes_runs_hashes_check", "request_hash ~ '^[a-f0-9]{64}$' AND manifest_hash ~ '^[a-f0-9]{64}$'");
            t.HasCheckConstraint("second_half_minutes_runs_dates_check", "from_date <= to_date AND from_date >= make_date(season_end_year - 1, 10, 1) AND to_date < make_date(season_end_year, 10, 1)");
            t.HasCheckConstraint("second_half_minutes_runs_settings_check", "jsonb_typeof(settings_json) = 'object'");
            t.HasCheckConstraint("second_half_minutes_runs_status_check", "status IN ('queued','running','completed','cancelled','failed')");
            t.HasCheckConstraint("second_half_minutes_runs_lease_check", "(lease_token IS NULL) = (lease_expires_at IS NULL)");
        });
        b.HasKey(x => x.RunId).HasName("second_half_minutes_runs_pkey");
        b.Property(x => x.RunId).HasColumnName("run_id").ValueGeneratedNever();
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        b.Property(x => x.RequestHash).HasColumnName("request_hash");
        b.Property(x => x.DatasetId).HasColumnName("dataset_id");
        b.Property(x => x.ManifestHash).HasColumnName("manifest_hash");
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.FromDate).HasColumnName("from_date");
        b.Property(x => x.ToDate).HasColumnName("to_date");
        b.Property(x => x.SettingsJson).HasColumnName("settings_json").HasColumnType("jsonb");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.LeaseToken).HasColumnName("lease_token");
        b.Property(x => x.LeaseExpiresAt).HasColumnName("lease_expires_at");
        b.Property(x => x.ErrorCode).HasColumnName("error_code");
        b.HasOne<HistoricalPlayerDatasetRecord>().WithMany().HasForeignKey(x => x.DatasetId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("second_half_minutes_runs_dataset_fkey");
        b.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName("second_half_minutes_runs_idempotency_key");
        b.HasIndex(x => x.DatasetId).HasDatabaseName("second_half_minutes_runs_dataset_idx");
        b.HasIndex(x => new { x.Status, x.CreatedAt, x.RunId }).HasDatabaseName("second_half_minutes_runs_queue_idx");
    }
}

internal sealed class SecondHalfMinutesRunGameRecordConfiguration : IEntityTypeConfiguration<SecondHalfMinutesRunGameRecord>
{
    public void Configure(EntityTypeBuilder<SecondHalfMinutesRunGameRecord> b)
    {
        b.ToTable("second_half_minutes_run_games", "ml", t =>
        {
            t.HasCheckConstraint("second_half_minutes_run_games_status_check", "status IN ('pending','predicted','completed','skipped','failed')");
            t.HasCheckConstraint("second_half_minutes_run_games_prediction_check",
                "(prediction_json IS NULL OR jsonb_typeof(prediction_json) = 'object') AND (status NOT IN ('predicted','completed') OR prediction_json IS NOT NULL)");
        });
        b.HasKey(x => new { x.RunId, x.GameId }).HasName("second_half_minutes_run_games_pkey");
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.GameId).HasColumnName("game_id");
        b.Property(x => x.GameDate).HasColumnName("game_date");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.PredictionJson).HasColumnName("prediction_json").HasColumnType("jsonb");
        b.Property(x => x.ErrorCode).HasColumnName("error_code");
        b.Property(x => x.UpdatedAt).HasColumnName("updated_at");
        b.HasOne<SecondHalfMinutesRunRecord>().WithMany().HasForeignKey(x => x.RunId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("second_half_minutes_run_games_run_fkey");
        b.HasOne<Game>().WithMany().HasForeignKey(x => x.GameId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("second_half_minutes_run_games_game_fkey");
        b.HasIndex(x => new { x.RunId, x.Status, x.GameDate, x.GameId }).HasDatabaseName("second_half_minutes_run_games_queue_idx");
        b.HasIndex(x => x.GameId).HasDatabaseName("second_half_minutes_run_games_game_idx");
    }
}

internal sealed class SecondHalfMinutesRunScoreRecordConfiguration : IEntityTypeConfiguration<SecondHalfMinutesRunScoreRecord>
{
    public void Configure(EntityTypeBuilder<SecondHalfMinutesRunScoreRecord> b)
    {
        b.ToTable("second_half_minutes_run_scores", "ml", t =>
        {
            t.HasCheckConstraint("second_half_minutes_run_scores_revision_check", "revision > 0");
            t.HasCheckConstraint("second_half_minutes_run_scores_truth_hash_check", "truth_hash ~ '^[a-f0-9]{64}$'");
            t.HasCheckConstraint("second_half_minutes_run_scores_label_status_check", "label_status IN ('valid','missing','review_excluded')");
            t.HasCheckConstraint("second_half_minutes_run_scores_payload_check", "jsonb_typeof(score_json) = 'object'");
        });
        b.HasKey(x => new { x.RunId, x.GameId, x.Revision }).HasName("second_half_minutes_run_scores_pkey");
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.GameId).HasColumnName("game_id");
        b.Property(x => x.Revision).HasColumnName("revision");
        b.Property(x => x.TruthHash).HasColumnName("truth_hash");
        b.Property(x => x.LabelStatus).HasColumnName("label_status");
        b.Property(x => x.ScoreJson).HasColumnName("score_json").HasColumnType("jsonb");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasOne<SecondHalfMinutesRunGameRecord>().WithMany().HasForeignKey(x => new { x.RunId, x.GameId })
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("second_half_minutes_run_scores_game_fkey");
    }
}

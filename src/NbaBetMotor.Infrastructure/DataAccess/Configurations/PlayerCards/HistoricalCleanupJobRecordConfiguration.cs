using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class HistoricalCleanupJobRecordConfiguration : IEntityTypeConfiguration<HistoricalCleanupJobRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalCleanupJobRecord> b)
    {
        // SQL migration owns its transactional state machine, partial indexes, and guards.
        b.ToTable("historical_cleanup_jobs", "ml", t => t.ExcludeFromMigrations());
        b.HasKey(x => x.CleanupId);
        b.Property(x => x.CleanupId).HasColumnName("cleanup_id");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.DatasetId).HasColumnName("dataset_id");
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.JobIds).HasColumnName("job_ids");
        b.Property(x => x.RequestKeyHashes).HasColumnName("request_key_hashes");
        b.Property(x => x.ScopeFingerprint).HasColumnName("scope_fingerprint");
        b.Property(x => x.ConfirmationText).HasColumnName("confirmation_text");
        b.Property(x => x.ExpectedCounts).HasColumnName("expected_counts").HasColumnType("jsonb");
        b.Property(x => x.DeletedCounts).HasColumnName("deleted_counts").HasColumnType("jsonb");
        b.Property(x => x.PreviousDatasetStatus).HasColumnName("previous_dataset_status");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.Phase).HasColumnName("phase");
        b.Property(x => x.Checkpoint).HasColumnName("checkpoint").HasColumnType("jsonb");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.DestructiveStartedAt).HasColumnName("destructive_started_at");
        b.Property(x => x.HeartbeatAt).HasColumnName("heartbeat_at");
        b.Property(x => x.LeaseOwner).HasColumnName("lease_owner");
        b.Property(x => x.LeaseExpiresAt).HasColumnName("lease_expires_at");
        b.Property(x => x.LeaseEpoch).HasColumnName("lease_epoch");
        b.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        b.Property(x => x.ErrorCode).HasColumnName("error_code");
        b.Property(x => x.Message).HasColumnName("message");
        b.Property(x => x.AuthorizationTransactionId).HasColumnName("authorization_transaction_id");
        b.Property(x => x.AuthorizationBackendPid).HasColumnName("authorization_backend_pid");
        b.Property(x => x.AuthorizationOperation).HasColumnName("authorization_operation");
    }
}

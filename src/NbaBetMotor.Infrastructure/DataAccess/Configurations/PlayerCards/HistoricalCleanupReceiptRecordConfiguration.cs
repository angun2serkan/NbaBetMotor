using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class HistoricalCleanupReceiptRecordConfiguration : IEntityTypeConfiguration<HistoricalCleanupReceiptRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalCleanupReceiptRecord> b)
    {
        b.ToTable("historical_cleanup_receipts", "ml", t =>
        {
            t.HasCheckConstraint("historical_cleanup_receipts_shape_check", "job_id > 0 AND cardinality(job_ids) > 0 AND job_id = ANY(job_ids) AND cardinality(request_key_hashes) = cardinality(job_ids) AND array_position(request_key_hashes,NULL) IS NULL AND btrim(idempotency_key) <> '' AND length(idempotency_key) <= 160 AND scope_fingerprint ~ '^[a-f0-9]{64}$' AND jsonb_typeof(counts_json) = 'object'");
        });
        b.HasKey(x => x.CleanupId).HasName("historical_cleanup_receipts_pkey");
        b.Property(x => x.CleanupId).HasColumnName("cleanup_id").ValueGeneratedNever();
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.DatasetId).HasColumnName("dataset_id");
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.JobIds).HasColumnName("job_ids").HasColumnType("bigint[]");
        b.Property(x => x.RequestKeyHashes).HasColumnName("request_key_hashes").HasColumnType("text[]");
        b.Property(x => x.ScopeFingerprint).HasColumnName("scope_fingerprint");
        b.Property(x => x.CountsJson).HasColumnName("counts_json").HasColumnType("jsonb");
        b.Property(x => x.TransactionId).HasColumnName("transaction_id");
        b.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        b.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName("historical_cleanup_receipts_idempotency_key");
        b.HasIndex(x => x.RequestKeyHashes).HasMethod("gin").HasDatabaseName("historical_cleanup_receipts_request_keys_idx");
    }
}

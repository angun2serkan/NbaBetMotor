using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class AnnualCardJobRecordConfiguration : IEntityTypeConfiguration<AnnualCardJobRecord>
{
    public void Configure(EntityTypeBuilder<AnnualCardJobRecord> b)
    {
        b.ToTable("annual_card_jobs", "ml", t =>
        {
            t.HasCheckConstraint("annual_card_jobs_status_check", "status IN ('queued','capturing','running','cancel_requested','succeeded','partial','failed','cancelled','interrupted')");
            t.HasCheckConstraint("annual_card_jobs_readiness_check", "readiness_status IN ('unknown','ready','waiting_source','blocked_quality')");
            t.HasCheckConstraint("annual_card_jobs_year_check", "season_end_year BETWEEN 1947 AND 9998");
            t.HasCheckConstraint("annual_card_jobs_key_check", "length(btrim(idempotency_key)) BETWEEN 1 AND 160");
            t.HasCheckConstraint("annual_card_jobs_counts_check", "game_count >= 0 AND player_count >= 0 AND excluded_game_count >= 0 AND excluded_game_count <= game_count");
            t.HasCheckConstraint("annual_card_jobs_success_check", "status <> 'succeeded' OR (snapshot_id IS NOT NULL AND run_id IS NOT NULL AND publication_id IS NOT NULL)");
        });
        b.HasKey(x => x.JobId).HasName("annual_card_jobs_pkey");
        b.Property(x => x.JobId).HasColumnName("job_id").UseIdentityAlwaysColumn();
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").IsRequired();
        b.Property(x => x.ParentJobId).HasColumnName("parent_job_id");
        b.Property(x => x.Status).HasColumnName("status").IsRequired();
        b.Property(x => x.ReadinessStatus).HasColumnName("readiness_status").IsRequired();
        b.Property(x => x.SnapshotId).HasColumnName("snapshot_id");
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.PublicationId).HasColumnName("publication_id");
        b.Property(x => x.ExpectedHeadPublicationId).HasColumnName("expected_head_publication_id");
        b.Property(x => x.GameCount).HasColumnName("game_count");
        b.Property(x => x.PlayerCount).HasColumnName("player_count");
        b.Property(x => x.ExcludedGameCount).HasColumnName("excluded_game_count");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.ErrorCode).HasColumnName("error_code");
        b.Property(x => x.Message).HasColumnName("message");
        b.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne<AnnualCardJobRecord>().WithMany().HasForeignKey(x => x.ParentJobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CardInputSnapshotRecord>().WithMany().HasForeignKey(x => x.SnapshotId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CardGenerationRunRecord>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.PublicationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.ExpectedHeadPublicationId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName("annual_card_jobs_idempotency_key");
        b.HasIndex(x => new { x.Status, x.JobId }).HasDatabaseName("annual_card_jobs_status_idx");
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class DailyCardJobRecordConfiguration : IEntityTypeConfiguration<DailyCardJobRecord>
{
    public void Configure(EntityTypeBuilder<DailyCardJobRecord> b)
    {
        b.ToTable("daily_card_jobs", "ml", t =>
        {
            t.HasCheckConstraint("daily_card_jobs_status_check", "status IN ('queued','running','cancel_requested','succeeded','partial','failed','cancelled','interrupted')");
            t.HasCheckConstraint("daily_card_jobs_dates_check", "from_date >= make_date(season_end_year - 1,10,1) AND to_date <= make_date(season_end_year,10,1) AND to_date >= from_date AND to_date - from_date < 366");
            t.HasCheckConstraint("daily_card_jobs_key_check", "length(btrim(idempotency_key)) BETWEEN 1 AND 160");
        });
        b.HasKey(x => x.JobId).HasName("daily_card_jobs_pkey");
        b.Property(x => x.JobId).HasColumnName("job_id").UseIdentityAlwaysColumn();
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.FromDate).HasColumnName("from_date");
        b.Property(x => x.ToDate).HasColumnName("to_date");
        b.Property(x => x.ReferencePublicationId).HasColumnName("reference_publication_id");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").IsRequired();
        b.Property(x => x.ParentJobId).HasColumnName("parent_job_id");
        b.Property(x => x.Status).HasColumnName("status").IsRequired();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.StartedAt).HasColumnName("started_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.ReferencePublicationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<DailyCardJobRecord>().WithMany().HasForeignKey(x => x.ParentJobId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName("daily_card_jobs_idempotency_key");
        b.HasIndex(x => new { x.Status, x.JobId }).HasDatabaseName("daily_card_jobs_status_idx");
    }
}

internal sealed class DailyCardJobDayRecordConfiguration : IEntityTypeConfiguration<DailyCardJobDayRecord>
{
    public void Configure(EntityTypeBuilder<DailyCardJobDayRecord> b)
    {
        b.ToTable("daily_card_job_days", "ml", t =>
        {
            t.HasCheckConstraint("daily_card_job_days_status_check", "status IN ('queued','capturing','running','succeeded','partial','failed','waiting_source','blocked_quality','cancelled','interrupted')");
            t.HasCheckConstraint("daily_card_job_days_counts_check", "game_count >= 0 AND player_count >= 0 AND excluded_game_count >= 0 AND excluded_game_count <= game_count");
            t.HasCheckConstraint("daily_card_job_days_success_check", "status <> 'succeeded' OR (snapshot_id IS NOT NULL AND run_id IS NOT NULL AND publication_id IS NOT NULL)");
        });
        b.HasKey(x => new { x.JobId, x.AsOfDateExclusive }).HasName("daily_card_job_days_pkey");
        b.Property(x => x.JobId).HasColumnName("job_id");
        b.Property(x => x.AsOfDateExclusive).HasColumnName("as_of_date_exclusive");
        b.Property(x => x.Status).HasColumnName("status").IsRequired();
        b.Property(x => x.SnapshotId).HasColumnName("snapshot_id");
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.PublicationId).HasColumnName("publication_id");
        b.Property(x => x.ExpectedHeadPublicationId).HasColumnName("expected_head_publication_id");
        b.Property(x => x.GameCount).HasColumnName("game_count");
        b.Property(x => x.PlayerCount).HasColumnName("player_count");
        b.Property(x => x.ExcludedGameCount).HasColumnName("excluded_game_count");
        b.Property(x => x.ErrorCode).HasColumnName("error_code");
        b.Property(x => x.Message).HasColumnName("message");
        b.HasOne<DailyCardJobRecord>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CardInputSnapshotRecord>().WithMany().HasForeignKey(x => x.SnapshotId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CardGenerationRunRecord>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.PublicationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.ExpectedHeadPublicationId).OnDelete(DeleteBehavior.Restrict);
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class DataReviewConfiguration : IEntityTypeConfiguration<DataReviewCase>, IEntityTypeConfiguration<DataReviewChange>
{
    public void Configure(EntityTypeBuilder<DataReviewCase> b)
    {
        b.ToTable("data_review_cases", "nba", t =>
        {
            t.HasCheckConstraint("data_review_cases_status_check", "status IN ('pending','draft','approved','superseded')");
            t.HasCheckConstraint("data_review_cases_version_check", "version > 0");
        });
        b.HasKey(x => x.ReviewId).HasName("data_review_cases_pkey"); b.Property(x => x.ReviewId).HasColumnName("review_id").UseIdentityAlwaysColumn();
        b.Property(x => x.GameId).HasColumnName("game_id"); b.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id");
        b.Property(x => x.SourceFingerprint).HasColumnName("source_fingerprint").HasMaxLength(64);
        b.Property(x => x.ConfirmedChecksJson).HasColumnName("confirmed_checks_json").HasColumnType("jsonb").HasDefaultValue("[]");
        b.Property(x => x.SourceJson).HasColumnName("source_json").HasColumnType("jsonb");
        b.Property(x => x.DraftJson).HasColumnName("draft_json").HasColumnType("jsonb"); b.Property(x => x.IssuesJson).HasColumnName("issues_json").HasColumnType("jsonb");
        b.Property(x => x.Status).HasColumnName("status"); b.Property(x => x.IsCurrent).HasColumnName("is_current");
        b.Property(x => x.KeepsApprovedData).HasColumnName("keeps_approved_data");
        b.Property(x => x.Version).HasColumnName("version"); b.Property(x => x.Reason).HasColumnName("reason"); b.Property(x => x.Reviewer).HasColumnName("reviewer");
        b.Property(x => x.CreatedAt).HasColumnName("created_at"); b.Property(x => x.UpdatedAt).HasColumnName("updated_at"); b.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        b.HasOne<Game>().WithMany().HasForeignKey(x => x.GameId).OnDelete(DeleteBehavior.NoAction);
        b.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.SourceSnapshotId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => x.GameId).IsUnique().HasFilter("is_current").HasDatabaseName("data_review_cases_current_idx");
    }
    public void Configure(EntityTypeBuilder<DataReviewChange> b)
    {
        b.ToTable("data_review_changes", "nba"); b.HasKey(x => x.ChangeId).HasName("data_review_changes_pkey");
        b.Property(x => x.ChangeId).HasColumnName("change_id").UseIdentityAlwaysColumn(); b.Property(x => x.ReviewId).HasColumnName("review_id");
        b.Property(x => x.Version).HasColumnName("version"); b.Property(x => x.ChangesJson).HasColumnName("changes_json").HasColumnType("jsonb");
        b.Property(x => x.ConfirmedChecksJson).HasColumnName("confirmed_checks_json").HasColumnType("jsonb").HasDefaultValue("[]");
        b.Property(x => x.Reason).HasColumnName("reason"); b.Property(x => x.Reviewer).HasColumnName("reviewer"); b.Property(x => x.ApprovedAt).HasColumnName("approved_at");
        b.HasOne<DataReviewCase>().WithMany().HasForeignKey(x => x.ReviewId).OnDelete(DeleteBehavior.NoAction);
        b.HasIndex(x => new { x.ReviewId, x.Version }).IsUnique().HasDatabaseName("data_review_changes_version_idx");
    }
}

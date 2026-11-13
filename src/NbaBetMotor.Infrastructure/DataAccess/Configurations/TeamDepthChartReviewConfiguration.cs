using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamDepthChartReviewConfiguration : IEntityTypeConfiguration<TeamDepthChartReview>
{
    public void Configure(EntityTypeBuilder<TeamDepthChartReview> builder)
    {
        builder.ToTable("team_depth_chart_reviews", "nba", table =>
        {
            table.HasCheckConstraint("team_depth_chart_reviews_status_check", "status IN ('pending','needs_changes','reviewed')");
            table.HasCheckConstraint("team_depth_chart_reviews_notes_check", "notes IS NULL OR length(notes) <= 2000");
        });
        builder.HasKey(x => x.ReviewId).HasName("team_depth_chart_reviews_pkey");
        builder.Property(x => x.ReviewId).HasColumnName("review_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.SourceVersionId).HasColumnName("source_version_id").HasColumnType("bigint");
        builder.Property(x => x.LayoutRevisionId).HasColumnName("layout_revision_id").HasColumnType("bigint");
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired();
        builder.Property(x => x.Notes).HasColumnName("notes").HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasOne<TeamSeason>().WithMany().HasForeignKey(x => x.TeamSeasonId).OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("team_depth_chart_reviews_team_fkey");
        builder.HasOne<TeamDepthChartVersion>().WithMany().HasForeignKey(x => new { x.TeamSeasonId, x.SourceVersionId })
            .HasPrincipalKey(x => new { x.TeamSeasonId, x.VersionId }).OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("team_depth_chart_reviews_source_fkey");
        builder.HasOne<TeamDepthChartLayoutRevision>().WithMany().HasForeignKey(x => new { x.TeamSeasonId, x.LayoutRevisionId })
            .HasPrincipalKey(x => new { x.TeamSeasonId, x.RevisionId }).OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("team_depth_chart_reviews_layout_fkey");
        builder.HasIndex(x => new { x.TeamSeasonId, x.ReviewId }).IsDescending(false, true)
            .HasDatabaseName("team_depth_chart_reviews_team_latest_idx");
    }
}

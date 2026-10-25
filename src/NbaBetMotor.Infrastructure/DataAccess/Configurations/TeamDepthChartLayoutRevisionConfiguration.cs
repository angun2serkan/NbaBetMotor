using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamDepthChartLayoutRevisionConfiguration : IEntityTypeConfiguration<TeamDepthChartLayoutRevision>
{
    public void Configure(EntityTypeBuilder<TeamDepthChartLayoutRevision> builder)
    {
        builder.ToTable("team_depth_chart_layout_revisions", "nba", table =>
        {
            table.HasCheckConstraint("team_depth_chart_layout_revisions_kind_check", "kind IN ('manual','reset')");
            table.HasCheckConstraint("team_depth_chart_layout_revisions_parent_check", "parent_revision_id IS NULL OR parent_revision_id <> revision_id");
        });
        builder.HasKey(x => x.RevisionId).HasName("team_depth_chart_layout_revisions_pkey");
        builder.Property(x => x.RevisionId).HasColumnName("revision_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.BaseSourceVersionId).HasColumnName("base_source_version_id").HasColumnType("bigint");
        builder.Property(x => x.ParentRevisionId).HasColumnName("parent_revision_id").HasColumnType("bigint");
        builder.Property(x => x.Kind).HasColumnName("kind").HasColumnType("text").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasAlternateKey(x => new { x.TeamSeasonId, x.RevisionId }).HasName("team_depth_chart_layout_revisions_team_revision_key");
        builder.HasOne<TeamSeason>().WithMany().HasForeignKey(x => x.TeamSeasonId).OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("team_depth_chart_layout_revisions_team_season_fkey");
        builder.HasOne<TeamDepthChartVersion>().WithMany().HasForeignKey(x => new { x.TeamSeasonId, x.BaseSourceVersionId })
            .HasPrincipalKey(x => new { x.TeamSeasonId, x.VersionId }).OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("team_depth_chart_layout_revisions_base_version_fkey");
        builder.HasOne<TeamDepthChartLayoutRevision>().WithMany().HasForeignKey(x => new { x.TeamSeasonId, x.ParentRevisionId })
            .HasPrincipalKey(x => new { x.TeamSeasonId, x.RevisionId }).OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("team_depth_chart_layout_revisions_parent_fkey");
        builder.HasIndex(x => new { x.TeamSeasonId, x.CreatedAt, x.RevisionId }).IsDescending(false, true, true)
            .HasDatabaseName("team_depth_chart_layout_revisions_team_time_idx");
    }
}

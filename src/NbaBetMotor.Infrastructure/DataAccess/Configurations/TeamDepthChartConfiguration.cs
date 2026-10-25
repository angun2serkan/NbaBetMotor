using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamDepthChartConfiguration : IEntityTypeConfiguration<TeamDepthChart>
{
    public void Configure(EntityTypeBuilder<TeamDepthChart> builder)
    {
        builder.ToTable("team_depth_charts", "nba", table =>
            table.HasCheckConstraint("team_depth_charts_time_check", "updated_at >= created_at"));
        builder.HasKey(x => x.TeamSeasonId).HasName("team_depth_charts_pkey");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint").ValueGeneratedNever();
        builder.Property(x => x.CurrentVersionId).HasColumnName("current_version_id").HasColumnType("bigint");
        builder.Property(x => x.LastSuccessfulSnapshotId).HasColumnName("last_successful_snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.CurrentLayoutRevisionId).HasColumnName("current_layout_revision_id").HasColumnType("bigint");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasOne<TeamSeason>().WithMany().HasForeignKey(x => x.TeamSeasonId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_depth_charts_team_season_id_fkey");
        builder.HasOne<TeamDepthChartVersion>().WithMany().HasForeignKey(x => new { x.TeamSeasonId, x.CurrentVersionId })
            .HasPrincipalKey(x => new { x.TeamSeasonId, x.VersionId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_depth_charts_current_version_fkey");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.LastSuccessfulSnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_depth_charts_last_snapshot_fkey");
        builder.HasOne<TeamDepthChartLayoutRevision>().WithMany().HasForeignKey(x => new { x.TeamSeasonId, x.CurrentLayoutRevisionId })
            .HasPrincipalKey(x => new { x.TeamSeasonId, x.RevisionId }).OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("team_depth_charts_current_layout_revision_fkey");
    }
}

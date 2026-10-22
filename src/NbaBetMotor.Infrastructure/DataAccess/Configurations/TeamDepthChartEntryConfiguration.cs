using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamDepthChartEntryConfiguration : IEntityTypeConfiguration<TeamDepthChartEntry>
{
    public void Configure(EntityTypeBuilder<TeamDepthChartEntry> builder)
    {
        builder.ToTable("team_depth_chart_entries", "nba", table =>
        {
            table.HasCheckConstraint("team_depth_chart_entries_position_check", "position_code IN ('PG','SG','SF','PF','C')");
            table.HasCheckConstraint("team_depth_chart_entries_order_check", "source_order > 0");
            table.HasCheckConstraint("team_depth_chart_entries_stats_check", "minutes_played >= 0 AND points_per_game >= 0 AND rebounds_per_game >= 0 AND assists_per_game >= 0");
        });
        builder.HasKey(x => new { x.VersionId, x.PositionCode, x.SourceOrder }).HasName("team_depth_chart_entries_pkey");
        builder.Property(x => x.VersionId).HasColumnName("version_id").HasColumnType("bigint");
        builder.Property(x => x.PositionCode).HasColumnName("position_code").HasColumnType("text").IsRequired();
        builder.Property(x => x.SourceOrder).HasColumnName("source_order").HasColumnType("smallint");
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.SourcePlayerName).HasColumnName("source_player_name").HasColumnType("text").IsRequired();
        builder.Property(x => x.PositionRaw).HasColumnName("position_raw").HasColumnType("text").IsRequired();
        builder.Property(x => x.MinutesPlayed).HasColumnName("minutes_played").HasColumnType("numeric(12,3)");
        builder.Property(x => x.PointsPerGame).HasColumnName("points_per_game").HasColumnType("numeric(12,3)");
        builder.Property(x => x.ReboundsPerGame).HasColumnName("rebounds_per_game").HasColumnType("numeric(12,3)");
        builder.Property(x => x.AssistsPerGame).HasColumnName("assists_per_game").HasColumnType("numeric(12,3)");
        builder.Property(x => x.WinShares).HasColumnName("win_shares").HasColumnType("numeric(12,3)");
        builder.Property(x => x.SourceStatsRaw).HasColumnName("source_stats_raw").HasColumnType("text");
        builder.HasOne<TeamDepthChartVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_depth_chart_entries_version_id_fkey");
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_depth_chart_entries_player_id_fkey");
        builder.HasIndex(x => new { x.VersionId, x.PositionCode, x.PlayerId }).IsUnique().HasDatabaseName("team_depth_chart_entries_position_player_key");
        builder.HasIndex(x => new { x.PlayerId, x.VersionId }).HasDatabaseName("team_depth_chart_entries_player_idx");
    }
}

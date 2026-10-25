using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamDepthChartVersionConfiguration : IEntityTypeConfiguration<TeamDepthChartVersion>
{
    public void Configure(EntityTypeBuilder<TeamDepthChartVersion> builder)
    {
        builder.ToTable("team_depth_chart_versions", "nba", table =>
        {
            table.HasCheckConstraint("team_depth_chart_versions_hash_check", "content_sha256 ~ '^[a-f0-9]{64}$'");
            table.HasCheckConstraint("team_depth_chart_versions_kind_check", "chart_kind IN ('season_summary','current_snapshot')");
            table.HasCheckConstraint("team_depth_chart_versions_warnings_check", "jsonb_typeof(warnings_json) = 'array'");
        });
        builder.HasKey(x => x.VersionId).HasName("team_depth_chart_versions_pkey");
        builder.Property(x => x.VersionId).HasColumnName("version_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ParserVersion).HasColumnName("parser_version").HasColumnType("text").IsRequired();
        builder.Property(x => x.ContentSha256).HasColumnName("content_sha256").HasColumnType("text").IsRequired();
        builder.Property(x => x.ChartKind).HasColumnName("chart_kind").HasColumnType("text").IsRequired();
        builder.Property(x => x.WarningsJson).HasColumnName("warnings_json").HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasOne<TeamSeason>().WithMany().HasForeignKey(x => x.TeamSeasonId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_depth_chart_versions_team_season_id_fkey");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.SourceSnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_depth_chart_versions_snapshot_fkey");
        builder.HasAlternateKey(x => new { x.TeamSeasonId, x.VersionId }).HasName("team_depth_chart_versions_team_version_key");
        builder.HasIndex(x => new { x.TeamSeasonId, x.ParserVersion, x.ContentSha256 }).IsUnique().HasDatabaseName("team_depth_chart_versions_content_key");
        builder.HasIndex(x => new { x.TeamSeasonId, x.CreatedAt, x.VersionId }).IsDescending(false, true, true).HasDatabaseName("team_depth_chart_versions_team_time_idx");
    }
}

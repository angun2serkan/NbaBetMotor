using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class ScrapeRunTeamSeasonConfiguration : IEntityTypeConfiguration<ScrapeRunTeamSeason>
{
    public void Configure(EntityTypeBuilder<ScrapeRunTeamSeason> builder)
    {
        builder.ToTable("scrape_run_team_seasons", "nba", table =>
        {
            table.HasCheckConstraint("scrape_run_team_seasons_status_check", "status IN ('pending','processing','succeeded','unchanged','already_saved','source_unavailable','failed','interrupted','cancelled')");
            table.HasCheckConstraint("scrape_run_team_seasons_attempts_check", "attempts >= 0");
            table.HasCheckConstraint("scrape_run_team_seasons_time_check", "finished_at >= started_at");
            table.HasCheckConstraint("scrape_run_team_seasons_result_check", "status NOT IN ('succeeded','unchanged','already_saved') OR result_version_id IS NOT NULL");
            table.HasCheckConstraint("scrape_run_team_seasons_snapshot_check", "status NOT IN ('succeeded','unchanged') OR source_snapshot_id IS NOT NULL");
        });
        builder.HasKey(x => new { x.RunId, x.TeamSeasonId }).HasName("scrape_run_team_seasons_pkey");
        builder.Property(x => x.RunId).HasColumnName("run_id").HasColumnType("bigint");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired();
        builder.Property(x => x.Attempts).HasColumnName("attempts").HasColumnType("integer");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ResultVersionId).HasColumnName("result_version_id").HasColumnType("bigint");
        builder.Property(x => x.ErrorCode).HasColumnName("error_code").HasColumnType("text");
        builder.Property(x => x.ErrorText).HasColumnName("error_text").HasColumnType("text");
        builder.Property(x => x.StartedAt).HasColumnName("started_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.FinishedAt).HasColumnName("finished_at").HasColumnType("timestamp with time zone");
        builder.HasOne<ScrapeRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_team_seasons_run_id_fkey");
        builder.HasOne<TeamSeason>().WithMany().HasForeignKey(x => x.TeamSeasonId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_team_seasons_team_season_id_fkey");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.SourceSnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_team_seasons_snapshot_fkey");
        builder.HasOne<TeamDepthChartVersion>().WithMany().HasForeignKey(x => new { x.TeamSeasonId, x.ResultVersionId })
            .HasPrincipalKey(x => new { x.TeamSeasonId, x.VersionId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_team_seasons_result_version_fkey");
        builder.HasIndex(x => new { x.RunId, x.Status, x.TeamSeasonId }).HasDatabaseName("scrape_run_team_seasons_status_idx");
        builder.HasIndex(x => new { x.TeamSeasonId, x.FinishedAt, x.RunId }).IsDescending(false, true, true).HasDatabaseName("scrape_run_team_seasons_team_time_idx");
    }
}

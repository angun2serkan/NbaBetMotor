using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class ScrapeRunSeasonConfiguration : IEntityTypeConfiguration<ScrapeRunSeason>
{
    public void Configure(EntityTypeBuilder<ScrapeRunSeason> builder)
    {
        builder.ToTable("scrape_run_seasons", "nba", table =>
        {
            table.HasCheckConstraint("scrape_run_seasons_status_check", "discovery_status IN ('pending','processing','succeeded','reused','failed','interrupted','cancelled')");
            table.HasCheckConstraint("scrape_run_seasons_count_check", "validated_team_count > 0");
            table.HasCheckConstraint("scrape_run_seasons_hash_check", "catalog_sha256 ~ '^[a-f0-9]{64}$'");
            table.HasCheckConstraint("scrape_run_seasons_time_check", "finished_at >= started_at");
            table.HasCheckConstraint("scrape_run_seasons_evidence_check", "discovery_status NOT IN ('succeeded','reused') OR (discovery_snapshot_id IS NOT NULL AND validated_team_count IS NOT NULL AND catalog_sha256 IS NOT NULL)");
            table.HasCheckConstraint("scrape_run_seasons_reuse_check", "(discovery_status = 'reused') = (catalog_source_run_id IS NOT NULL) AND (catalog_source_run_id IS NULL OR catalog_source_run_id <> run_id)");
        });
        builder.HasKey(x => new { x.RunId, x.SeasonId }).HasName("scrape_run_seasons_pkey");
        builder.Property(x => x.RunId).HasColumnName("run_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.DiscoveryStatus).HasColumnName("discovery_status").HasColumnType("text").IsRequired();
        builder.Property(x => x.DiscoverySnapshotId).HasColumnName("discovery_snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ParserVersion).HasColumnName("parser_version").HasColumnType("text").IsRequired();
        builder.Property(x => x.ValidatedTeamCount).HasColumnName("validated_team_count").HasColumnType("integer");
        builder.Property(x => x.CatalogSha256).HasColumnName("catalog_sha256").HasColumnType("text");
        builder.Property(x => x.CatalogSourceRunId).HasColumnName("catalog_source_run_id").HasColumnType("bigint");
        builder.Property(x => x.StartedAt).HasColumnName("started_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.FinishedAt).HasColumnName("finished_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ErrorCode).HasColumnName("error_code").HasColumnType("text");
        builder.Property(x => x.ErrorText).HasColumnName("error_text").HasColumnType("text");
        builder.HasOne<ScrapeRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_seasons_run_id_fkey");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_seasons_season_id_fkey");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.DiscoverySnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_seasons_snapshot_fkey");
        builder.HasOne<ScrapeRunSeason>().WithMany().HasForeignKey(x => new { x.CatalogSourceRunId, x.SeasonId })
            .HasPrincipalKey(x => new { x.RunId, x.SeasonId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_seasons_catalog_source_fkey");
        builder.HasIndex(x => new { x.RunId, x.DiscoveryStatus, x.SeasonId }).HasDatabaseName("scrape_run_seasons_status_idx");
        builder.HasIndex(x => new { x.SeasonId, x.FinishedAt, x.RunId }).IsDescending(false, true, true).HasDatabaseName("scrape_run_seasons_season_time_idx");
    }
}

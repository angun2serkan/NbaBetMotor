using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class ScrapeRunConfiguration : IEntityTypeConfiguration<ScrapeRun>
{
    public void Configure(EntityTypeBuilder<ScrapeRun> builder)
    {
        builder.ToTable("scrape_runs", "nba", table =>
        {
            table.HasCheckConstraint("scrape_runs_provider_check", "provider IN ('basketball_reference','nba','espn')");
            table.HasCheckConstraint("scrape_runs_provider_job_check", "(job_type = 'box_scores' AND provider IN ('basketball_reference','nba')) OR (job_type = 'depth_charts' AND provider IN ('basketball_reference','espn'))");
            table.HasCheckConstraint("scrape_runs_espn_season_check", "provider <> 'espn' OR season_end_year IS NOT DISTINCT FROM 2027");
            table.HasCheckConstraint("scrape_runs_check", "(finished_at >= started_at)");
            table.HasCheckConstraint("scrape_runs_mode_check", "(mode = ANY (ARRAY['historical'::text, 'daily'::text, 'manual'::text]))");
            table.HasCheckConstraint("scrape_runs_status_check", "(status = ANY (ARRAY['running'::text, 'succeeded'::text, 'partial'::text, 'failed'::text]))");
            table.HasCheckConstraint("scrape_runs_job_type_check", "job_type IN ('box_scores','depth_charts')");
        });
        builder.HasKey(x => x.RunId).HasName("scrape_runs_pkey");
        builder.Property(x => x.RunId).HasColumnName("run_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.Provider).HasColumnName("provider").HasColumnType("text").IsRequired().HasDefaultValue("basketball_reference");
        builder.Property(x => x.SourceGameUrl).HasColumnName("source_game_url").HasColumnType("text");
        builder.HasAlternateKey(x => new { x.RunId, x.Provider }).HasName("scrape_runs_run_provider_key");
        builder.Property(x => x.JobType).HasColumnName("job_type").HasColumnType("text").IsRequired().HasDefaultValueSql("'box_scores'::text");
        builder.Property(x => x.Mode).HasColumnName("mode").HasColumnType("text").IsRequired();
        builder.Property(x => x.StartedAt).HasColumnName("started_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.Property(x => x.FinishedAt).HasColumnName("finished_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired().HasDefaultValueSql("'running'::text");
        builder.Property(x => x.ParserVersion).HasColumnName("parser_version").HasColumnType("text").IsRequired();
        builder.Property(x => x.ErrorText).HasColumnName("error_text").HasColumnType("text");
        builder.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        builder.Property(x => x.FromDate).HasColumnName("from_date").HasColumnType("date");
        builder.Property(x => x.ToDate).HasColumnName("to_date").HasColumnType("date");
        builder.Property(x => x.ForceRefresh).HasColumnName("force_refresh").HasColumnType("boolean").HasDefaultValueSql("false");
        builder.Property(x => x.TargetGameKeys).HasColumnName("target_game_keys").HasColumnType("text[]");
        builder.Property(x => x.ParentRunId).HasColumnName("parent_run_id").HasColumnType("bigint");
        builder.Property(x => x.HistoryInferred).HasColumnName("history_inferred").HasColumnType("boolean").HasDefaultValueSql("false");
        builder.HasOne<ScrapeRun>().WithMany().HasForeignKey(x => x.ParentRunId).HasPrincipalKey(x => x.RunId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_runs_parent_run_id_fkey");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_runs_season_end_year_fkey");
    }
}

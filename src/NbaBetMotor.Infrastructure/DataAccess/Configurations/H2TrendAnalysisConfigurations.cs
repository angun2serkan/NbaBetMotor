using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities.Models;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

public sealed class H2TrendAnalysisRunConfiguration : IEntityTypeConfiguration<H2TrendAnalysisRun>
{
    public void Configure(EntityTypeBuilder<H2TrendAnalysisRun> b)
    {
        b.ToTable("h2_trend_analysis_runs", "ml");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasIndex(x => x.IdempotencyKey).IsUnique();
        b.HasIndex(x => new { x.Status, x.CreatedAt });
        b.HasOne<H2SnapshotRun>().WithMany().HasForeignKey(x => x.SourceRunId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.SourceRunId).HasColumnName("source_run_id");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        b.Property(x => x.Title).HasColumnName("title");
        b.Property(x => x.ToleranceSeconds).HasColumnName("tolerance_seconds");
        b.Property(x => x.MinGames).HasColumnName("min_games");
        b.Property(x => x.PeerWeight).HasColumnName("peer_weight");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.Error).HasColumnName("error");
        b.Property(x => x.ReportJson).HasColumnName("report_json");
    }
}

public sealed class H2TrendAnalysisSeasonConfiguration : IEntityTypeConfiguration<H2TrendAnalysisSeason>
{
    public void Configure(EntityTypeBuilder<H2TrendAnalysisSeason> b)
    {
        b.ToTable("h2_trend_analysis_seasons", "ml");
        b.HasKey(x => new { x.RunId, x.SeasonEndYear });
        b.HasOne<H2TrendAnalysisRun>().WithMany().HasForeignKey(x => x.RunId);
        b.HasOne<H2RoleSeasonData>().WithMany().HasForeignKey(x => x.DataHash).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.DataHash).HasColumnName("data_hash");
        b.Property(x => x.Forecasts).HasColumnName("forecasts");
        b.Property(x => x.ForecastHash).HasColumnName("forecast_hash");
        b.Property(x => x.SummaryJson).HasColumnName("summary_json");
    }
}

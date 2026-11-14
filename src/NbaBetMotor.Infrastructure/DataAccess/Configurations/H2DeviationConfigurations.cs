using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities.Models;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

public sealed class H2DeviationRunConfiguration : IEntityTypeConfiguration<H2DeviationRun>
{
    public void Configure(EntityTypeBuilder<H2DeviationRun> b)
    {
        b.ToTable("h2_deviation_runs", "ml");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.HasIndex(x => x.IdempotencyKey).IsUnique();
        b.HasIndex(x => x.MarginReportId).IsUnique();
        b.HasIndex(x => new { x.Status, x.CreatedAt });
        b.HasOne<H2TrendAnalysisRun>().WithMany().HasForeignKey(x => x.SourceRunId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.MarginReportId).HasColumnName("margin_report_id");
        b.Property(x => x.SourceRunId).HasColumnName("source_run_id");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        b.Property(x => x.Title).HasColumnName("title");
        b.Property(x => x.MarginTitle).HasColumnName("margin_title");
        b.Property(x => x.HistoryWindow).HasColumnName("history_window");
        b.Property(x => x.MinGames).HasColumnName("min_games");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.Error).HasColumnName("error");
        b.Property(x => x.ReportJson).HasColumnName("report_json");
        b.Property(x => x.MarginReportJson).HasColumnName("margin_report_json");
    }
}

public sealed class H2DeviationSeasonConfiguration : IEntityTypeConfiguration<H2DeviationSeason>
{
    public void Configure(EntityTypeBuilder<H2DeviationSeason> b)
    {
        b.ToTable("h2_deviation_seasons", "ml");
        b.HasKey(x => new { x.RunId, x.SeasonEndYear });
        b.HasOne<H2DeviationRun>().WithMany().HasForeignKey(x => x.RunId);
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.Forecasts).HasColumnName("forecasts");
        b.Property(x => x.ForecastHash).HasColumnName("forecast_hash");
    }
}

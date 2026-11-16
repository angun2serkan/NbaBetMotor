using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities.Models;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

public sealed class H2PerformanceRunConfiguration : IEntityTypeConfiguration<H2PerformanceRun>
{
    public void Configure(EntityTypeBuilder<H2PerformanceRun> b)
    {
        b.ToTable("h2_performance_runs", "ml");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("id").ValueGeneratedNever();
        b.HasIndex(x => x.IdempotencyKey).IsUnique();
        b.HasIndex(x => new { x.Status, x.CreatedAt });
        b.HasOne<H2FoulRun>().WithMany().HasForeignKey(x => x.SourceRunId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.SourceRunId).HasColumnName("source_run_id");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        b.Property(x => x.Title).HasColumnName("title");
        b.Property(x => x.CardWindow).HasColumnName("card_window");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.Error).HasColumnName("error");
        b.Property(x => x.ReportJson).HasColumnName("report_json");
    }
}

public sealed class H2PerformanceSeasonConfiguration : IEntityTypeConfiguration<H2PerformanceSeason>
{
    public void Configure(EntityTypeBuilder<H2PerformanceSeason> b)
    {
        b.ToTable("h2_performance_seasons", "ml");
        b.HasKey(x => new { x.RunId, x.SeasonEndYear });
        b.HasOne<H2PerformanceRun>().WithMany().HasForeignKey(x => x.RunId);
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.ForecastHash).HasColumnName("forecast_hash");
    }
}

public sealed class H2PerformanceGameConfiguration : IEntityTypeConfiguration<H2PerformanceGame>
{
    public void Configure(EntityTypeBuilder<H2PerformanceGame> b)
    {
        b.ToTable("h2_performance_games", "ml");
        b.HasKey(x => new { x.RunId, x.GameId });
        b.HasOne<H2PerformanceSeason>().WithMany().HasForeignKey(x => new { x.RunId, x.SeasonEndYear });
        b.HasIndex(x => new { x.RunId, x.SeasonEndYear, x.GameDate });
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.GameId).HasColumnName("game_id");
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.GameDate).HasColumnName("game_date");
        b.Property(x => x.Forecasts).HasColumnName("forecasts");
        b.Property(x => x.ForecastHash).HasColumnName("forecast_hash");
        b.Property(x => x.PlayerIndex).HasColumnName("player_index").HasColumnType("jsonb");
    }
}

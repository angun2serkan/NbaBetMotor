using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class ScrapeGapsViewConfiguration : IEntityTypeConfiguration<ScrapeGapsView>
{
    public void Configure(EntityTypeBuilder<ScrapeGapsView> builder)
    {
        builder.HasNoKey();
        builder.ToView("v_scrape_gaps", "nba");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonLabel).HasColumnName("season_label").HasColumnType("text");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.GameDate).HasColumnName("game_date").HasColumnType("date");
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasColumnType("text");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.TeamName).HasColumnName("team_name").HasColumnType("text");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property(x => x.ScopeLabel).HasColumnName("scope_label").HasColumnType("text");
        builder.Property(x => x.Dataset).HasColumnName("dataset").HasColumnType("text");
        builder.Property(x => x.CoverageState).HasColumnName("coverage_state").HasColumnType("text");
        builder.Property(x => x.RetryNeeded).HasColumnName("retry_needed").HasColumnType("boolean");
        builder.Property(x => x.CheckedAt).HasColumnName("checked_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ErrorText).HasColumnName("error_text").HasColumnType("text");
    }
}

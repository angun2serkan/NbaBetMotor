using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class BilyonerAutomationStateConfiguration : IEntityTypeConfiguration<BilyonerAutomationState>
{
    public void Configure(EntityTypeBuilder<BilyonerAutomationState> builder)
    {
        builder.ToTable("bilyoner_automation_state", "nba", table =>
            table.HasCheckConstraint("bilyoner_automation_state_singleton", "id = 1"));
        builder.HasKey(row => row.Id).HasName("bilyoner_automation_state_pkey");
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.Enabled).HasColumnName("enabled");
        builder.Property(row => row.LastBrowserSeenAtUtc).HasColumnName("last_browser_seen_at_utc");
    }
}

internal sealed class BilyonerBrowserJobConfiguration : IEntityTypeConfiguration<BilyonerBrowserJob>
{
    public void Configure(EntityTypeBuilder<BilyonerBrowserJob> builder)
    {
        builder.ToTable("bilyoner_browser_jobs", "nba");
        builder.HasKey(row => row.NbaGameId).HasName("bilyoner_browser_jobs_pkey");
        builder.Property(row => row.NbaGameId).HasColumnName("nba_game_id").HasMaxLength(10).ValueGeneratedNever();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24);
        builder.Property(row => row.LastSnapshotAtUtc).HasColumnName("last_snapshot_at_utc");
        builder.Property(row => row.Error).HasColumnName("error").HasMaxLength(250);
        builder.Property(row => row.UpdatedAtUtc).HasColumnName("updated_at_utc");
        builder.HasOne<HalftimeGame>().WithOne().HasForeignKey<BilyonerBrowserJob>(row => row.NbaGameId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("bilyoner_browser_jobs_fixture_fkey");
    }
}

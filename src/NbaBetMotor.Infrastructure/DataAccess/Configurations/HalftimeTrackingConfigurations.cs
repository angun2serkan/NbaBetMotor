using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class HalftimeTrackingStateConfiguration : IEntityTypeConfiguration<HalftimeTrackingState>
{
    public void Configure(EntityTypeBuilder<HalftimeTrackingState> builder)
    {
        builder.ToTable("halftime_tracking", "nba", table =>
        {
            table.HasCheckConstraint("halftime_tracking_status_check",
                "status IN ('waiting', 'watching', 'captured', 'partial', 'missed', 'source-error', 'postponed', 'expired')");
            table.HasCheckConstraint("halftime_tracking_revision_check", "first_revision > 0 AND revision >= first_revision");
            table.HasCheckConstraint("halftime_tracking_counts_check", "attempt_count > 0 AND retry_count BETWEEN 0 AND attempt_count");
        });
        builder.HasKey(x => x.NbaGameId).HasName("halftime_tracking_pkey");
        builder.Property(x => x.NbaGameId).HasColumnName("nba_game_id").HasMaxLength(10).ValueGeneratedNever();
        builder.Property(x => x.FixtureHomeTeam).HasColumnName("fixture_home_team").HasMaxLength(120);
        builder.Property(x => x.FixtureAwayTeam).HasColumnName("fixture_away_team").HasMaxLength(120);
        builder.Property(x => x.FixtureScheduledStartAtUtc).HasColumnName("fixture_scheduled_start_at_utc");
        builder.Property(x => x.Revision).HasColumnName("revision");
        builder.Property(x => x.FirstRevision).HasColumnName("first_revision");
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(16);
        builder.Property(x => x.Stage).HasColumnName("stage").HasMaxLength(48);
        builder.Property(x => x.Level).HasColumnName("level").HasMaxLength(16);
        builder.Property(x => x.Message).HasColumnName("message").HasMaxLength(500);
        builder.Property(x => x.LastCheckedAtUtc).HasColumnName("last_checked_at_utc");
        builder.Property(x => x.NextAttemptAtUtc).HasColumnName("next_attempt_at_utc");
        builder.Property(x => x.HalftimeConfirmedAtUtc).HasColumnName("halftime_confirmed_at_utc");
        builder.Property(x => x.LastConfirmedHalftimeAtUtc).HasColumnName("last_confirmed_halftime_at_utc");
        builder.Property(x => x.FirstSecondHalfAtUtc).HasColumnName("first_second_half_at_utc");
        builder.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        builder.Property(x => x.RetryCount).HasColumnName("retry_count");
        builder.Property(x => x.PendingCaptureJson).HasColumnName("pending_capture_json").HasColumnType("jsonb");
        builder.HasOne<HalftimeGame>().WithOne().HasForeignKey<HalftimeTrackingState>(x => x.NbaGameId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("halftime_tracking_fixture_fkey");
    }
}

internal sealed class HalftimeTrackingEventConfiguration : IEntityTypeConfiguration<HalftimeTrackingEvent>
{
    public void Configure(EntityTypeBuilder<HalftimeTrackingEvent> builder)
    {
        builder.ToTable("halftime_tracking_events", "nba");
        builder.HasKey(x => x.EventId).HasName("halftime_tracking_events_pkey");
        builder.Property(x => x.EventId).HasColumnName("event_id").UseIdentityAlwaysColumn();
        builder.Property(x => x.NbaGameId).HasColumnName("nba_game_id").HasMaxLength(10);
        builder.Property(x => x.Revision).HasColumnName("revision");
        builder.Property(x => x.Status).HasColumnName("status").HasMaxLength(16);
        builder.Property(x => x.Stage).HasColumnName("stage").HasMaxLength(48);
        builder.Property(x => x.Level).HasColumnName("level").HasMaxLength(16);
        builder.Property(x => x.Message).HasColumnName("message").HasMaxLength(500);
        builder.Property(x => x.OccurredAtUtc).HasColumnName("occurred_at_utc");
        builder.Property(x => x.AttemptCount).HasColumnName("attempt_count");
        builder.Property(x => x.RetryCount).HasColumnName("retry_count");
        builder.HasOne<HalftimeGame>().WithMany().HasForeignKey(x => x.NbaGameId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("halftime_tracking_events_fixture_fkey");
        builder.HasIndex(x => new { x.NbaGameId, x.Revision }).IsUnique().HasDatabaseName("halftime_tracking_events_revision_key");
    }
}

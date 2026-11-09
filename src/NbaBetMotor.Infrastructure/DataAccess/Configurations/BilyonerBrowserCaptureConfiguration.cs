using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class BilyonerBrowserCaptureConfiguration : IEntityTypeConfiguration<BilyonerBrowserCapture>
{
    public void Configure(EntityTypeBuilder<BilyonerBrowserCapture> builder)
    {
        builder.ToTable("bilyoner_browser_captures", "nba", table =>
        {
            table.HasCheckConstraint("bilyoner_browser_captures_event_id_check", "event_id ~ '^[0-9]{1,32}$'");
            table.HasCheckConstraint("bilyoner_browser_captures_teams_check", "btrim(team1) <> '' AND btrim(team2) <> '' AND team1 <> team2");
            table.HasCheckConstraint("bilyoner_browser_captures_time_check", """
                nba_confirmed_at_utc <= observed_at_utc AND observed_at_utc <= nba_verified_at_utc
                AND observed_at_utc <= received_at_utc AND nba_verified_at_utc <= recorded_at_utc
                AND received_at_utc <= recorded_at_utc
                """);
            table.HasCheckConstraint("bilyoner_browser_captures_markets_check", "jsonb_typeof(markets_json) = 'object'");
        });
        builder.HasKey(x => new { x.NbaGameId, x.EventId, x.ObservedAtUtc }).HasName("bilyoner_browser_captures_pkey");
        builder.Property(x => x.NbaGameId).HasColumnName("nba_game_id").HasMaxLength(10);
        builder.Property(x => x.EventId).HasColumnName("event_id").HasMaxLength(32);
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasMaxLength(500);
        builder.Property(x => x.Team1).HasColumnName("team1").HasMaxLength(120);
        builder.Property(x => x.Team2).HasColumnName("team2").HasMaxLength(120);
        builder.Property(x => x.Team1IsHome).HasColumnName("team1_is_home");
        builder.Property(x => x.BrowserClock).HasColumnName("browser_clock").HasMaxLength(48);
        builder.Property(x => x.ObservedAtUtc).HasColumnName("observed_at_utc");
        builder.Property(x => x.ReceivedAtUtc).HasColumnName("received_at_utc");
        builder.Property(x => x.NbaConfirmedAtUtc).HasColumnName("nba_confirmed_at_utc");
        builder.Property(x => x.NbaVerifiedAtUtc).HasColumnName("nba_verified_at_utc");
        builder.Property(x => x.RecordedAtUtc).HasColumnName("recorded_at_utc");
        builder.Property(x => x.MarketsJson).HasColumnName("markets_json").HasColumnType("jsonb");
        builder.HasOne<HalftimeGame>().WithMany().HasForeignKey(x => x.NbaGameId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("bilyoner_browser_captures_fixture_fkey");
    }
}

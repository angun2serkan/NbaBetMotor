using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class GameConfiguration : IEntityTypeConfiguration<Game>
{
    public void Configure(EntityTypeBuilder<Game> builder)
    {
        builder.ToTable("games", "nba", table =>
        {
            table.HasCheckConstraint("games_bref_game_id_check", "((bref_game_id IS NULL) OR (bref_game_id ~ '^[0-9]{9}[A-Z]{3}$'::text))");
            table.HasCheckConstraint("games_check", "(counts_toward_regular_season = (game_type = 'regular_season'::text))");
            table.HasCheckConstraint("games_game_type_check", "(game_type = ANY (ARRAY['regular_season'::text, 'preseason'::text, 'play_in'::text, 'playoffs'::text, 'nba_cup_final'::text, 'unknown'::text]))");
            table.HasCheckConstraint("games_status_check", "(status = ANY (ARRAY['scheduled'::text, 'postponed'::text, 'in_progress'::text, 'final'::text, 'cancelled'::text]))");
        });
        builder.HasKey(x => x.GameId).HasName("games_pkey");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.BrefGameId).HasColumnName("bref_game_id").HasColumnType("text");
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasColumnType("text");
        builder.Property(x => x.GameDate).HasColumnName("game_date").HasColumnType("date");
        builder.Property(x => x.ScheduledStartAt).HasColumnName("scheduled_start_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.SourceStartTimeText).HasColumnName("source_start_time_text").HasColumnType("text");
        builder.Property(x => x.SourceStartTimezone).HasColumnName("source_start_timezone").HasColumnType("text");
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired().HasDefaultValueSql("'scheduled'::text");
        builder.Property(x => x.GameType).HasColumnName("game_type").HasColumnType("text").IsRequired().HasDefaultValueSql("'unknown'::text");
        builder.Property(x => x.CountsTowardRegularSeason).HasColumnName("counts_toward_regular_season").HasColumnType("boolean").HasDefaultValueSql("false");
        builder.Property(x => x.NeutralSite).HasColumnName("neutral_site").HasColumnType("boolean").HasDefaultValueSql("false");
        builder.Property(x => x.VenueId).HasColumnName("venue_id").HasColumnType("bigint");
        builder.Property(x => x.Attendance).HasColumnName("attendance").HasColumnType("nba.stat_count");
        builder.Property(x => x.ElapsedSeconds).HasColumnName("elapsed_seconds").HasColumnType("nba.stat_count");
        builder.Property(x => x.OvertimeCount).HasColumnName("overtime_count").HasColumnType("nba.stat_count");
        builder.Property(x => x.Notes).HasColumnName("notes").HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasIndex(x => x.BrefGameId).IsUnique().HasDatabaseName("games_bref_game_id_key");
        builder.HasAlternateKey(x => new { x.GameId, x.SeasonId }).HasName("games_game_id_season_id_key");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonId).HasPrincipalKey(x => x.SeasonId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("games_season_id_fkey");
        builder.HasOne<Venue>().WithMany().HasForeignKey(x => x.VenueId).HasPrincipalKey(x => x.VenueId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("games_venue_id_fkey");
        builder.HasIndex(x => new { x.Status, x.GameDate }).HasDatabaseName("games_refresh_idx");
        builder.HasIndex(x => new { x.SeasonId, x.GameDate }).HasDatabaseName("games_season_date_idx");
    }
}

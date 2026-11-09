using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class HalftimeGameConfiguration : IEntityTypeConfiguration<HalftimeGame>
{
    public void Configure(EntityTypeBuilder<HalftimeGame> builder)
    {
        builder.ToTable("halftime_games", "nba", table =>
        {
            table.HasCheckConstraint("halftime_games_nba_id_check", "nba_game_id ~ '^[0-9]{10}$'");
            table.HasCheckConstraint("halftime_games_teams_check", "btrim(home_team) <> '' AND btrim(away_team) <> ''");
        });
        builder.HasKey(x => x.NbaGameId).HasName("halftime_games_pkey");
        builder.Property(x => x.NbaGameId).HasColumnName("nba_game_id").HasMaxLength(10).ValueGeneratedNever();
        builder.Property(x => x.HomeTeam).HasColumnName("home_team").HasMaxLength(120);
        builder.Property(x => x.AwayTeam).HasColumnName("away_team").HasMaxLength(120);
        builder.Property(x => x.ScheduledStartAtUtc).HasColumnName("scheduled_start_at_utc");
        builder.Property(x => x.GameId).HasColumnName("game_id");
        builder.Property(x => x.IsScheduleManaged).HasColumnName("is_schedule_managed").HasDefaultValue(false);
        builder.HasOne<Game>().WithMany().HasForeignKey(x => x.GameId)
            .OnDelete(DeleteBehavior.SetNull).HasConstraintName("halftime_games_game_fkey");
        builder.HasIndex(x => x.GameId).IsUnique().HasDatabaseName("halftime_games_game_key");
        builder.HasIndex(x => new { x.ScheduledStartAtUtc, x.NbaGameId }).HasDatabaseName("halftime_games_start_idx");
    }
}

internal sealed class HalftimeObservationConfiguration : IEntityTypeConfiguration<HalftimeObservation>
{
    public void Configure(EntityTypeBuilder<HalftimeObservation> builder)
    {
        builder.ToTable("halftime_observations", "nba", table =>
        {
            table.HasCheckConstraint("halftime_observations_score_check", "home_score >= 0 AND away_score >= 0");
            table.HasCheckConstraint("halftime_observations_time_check", "(confirmed_at_utc IS NULL OR confirmed_at_utc <= observed_at_utc) AND observed_at_utc <= recorded_at_utc");
        });
        builder.HasKey(x => x.NbaGameId).HasName("halftime_observations_pkey");
        builder.Property(x => x.NbaGameId).HasColumnName("nba_game_id").HasMaxLength(10).ValueGeneratedNever();
        builder.Property(x => x.ConfirmedAtUtc).HasColumnName("confirmed_at_utc");
        builder.Property(x => x.ObservedAtUtc).HasColumnName("observed_at_utc");
        builder.Property(x => x.RecordedAtUtc).HasColumnName("recorded_at_utc");
        builder.Property(x => x.HomeScore).HasColumnName("home_score");
        builder.Property(x => x.AwayScore).HasColumnName("away_score");
        builder.Property(x => x.StatisticsJson).HasColumnName("statistics_json").HasColumnType("jsonb");
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasMaxLength(500);
        builder.HasOne<HalftimeGame>().WithOne().HasForeignKey<HalftimeObservation>(x => x.NbaGameId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("halftime_observations_fixture_fkey");
    }
}

internal sealed class ManualHalftimeOddsObservationConfiguration : IEntityTypeConfiguration<ManualHalftimeOddsObservation>
{
    public void Configure(EntityTypeBuilder<ManualHalftimeOddsObservation> builder)
    {
        builder.ToTable("manual_halftime_odds_observations", "nba", table =>
        {
            table.HasCheckConstraint("manual_halftime_odds_submission_check", "submission_id <> '00000000-0000-0000-0000-000000000000'");
            table.HasCheckConstraint("manual_halftime_odds_time_check", "observed_at_utc <= recorded_at_utc");
        });
        builder.HasKey(x => x.SubmissionId).HasName("manual_halftime_odds_observations_pkey");
        builder.Property(x => x.SubmissionId).HasColumnName("submission_id").ValueGeneratedNever();
        builder.Property(x => x.NbaGameId).HasColumnName("nba_game_id").HasMaxLength(10);
        builder.Property(x => x.ObservedAtUtc).HasColumnName("observed_at_utc");
        builder.Property(x => x.RecordedAtUtc).HasColumnName("recorded_at_utc");
        builder.Property(x => x.Team1IsHome).HasColumnName("team1_is_home");
        builder.HasOne<HalftimeGame>().WithMany().HasForeignKey(x => x.NbaGameId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("manual_halftime_odds_fixture_fkey");
        builder.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.SubmissionId)
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("manual_halftime_odds_lines_observation_fkey");
        builder.HasIndex(x => new { x.NbaGameId, x.ObservedAtUtc, x.SubmissionId }).HasDatabaseName("manual_halftime_odds_game_observed_idx");
    }
}

internal sealed class ManualHalftimeOddsLineConfiguration : IEntityTypeConfiguration<ManualHalftimeOddsLine>
{
    public void Configure(EntityTypeBuilder<ManualHalftimeOddsLine> builder)
    {
        builder.ToTable("manual_halftime_odds_lines", "nba", table =>
        {
            table.HasCheckConstraint("manual_halftime_odds_lines_number_check", "line_no >= 0");
            table.HasCheckConstraint("manual_halftime_odds_lines_market_check", """
                (market = 'total' AND line > 0 AND handicap_side IS NULL
                    AND team1_odds IS NULL AND team2_odds IS NULL AND (over_odds IS NOT NULL OR under_odds IS NOT NULL))
                OR (market = 'handicap' AND line >= 0 AND handicap_side IS NOT NULL AND handicap_side IN ('team1', 'team2')
                    AND over_odds IS NULL AND under_odds IS NULL AND (team1_odds IS NOT NULL OR team2_odds IS NOT NULL))
                """);
            table.HasCheckConstraint("manual_halftime_odds_lines_line_check", "line <= 999.99 AND line = round(line, 2)");
            table.HasCheckConstraint("manual_halftime_odds_lines_prices_check", """
                (over_odds IS NULL OR (over_odds BETWEEN 1 AND 999.99 AND over_odds = round(over_odds, 2)))
                AND (under_odds IS NULL OR (under_odds BETWEEN 1 AND 999.99 AND under_odds = round(under_odds, 2)))
                AND (team1_odds IS NULL OR (team1_odds BETWEEN 1 AND 999.99 AND team1_odds = round(team1_odds, 2)))
                AND (team2_odds IS NULL OR (team2_odds BETWEEN 1 AND 999.99 AND team2_odds = round(team2_odds, 2)))
                """);
        });
        builder.HasKey(x => new { x.SubmissionId, x.LineNo }).HasName("manual_halftime_odds_lines_pkey");
        builder.Property(x => x.SubmissionId).HasColumnName("submission_id");
        builder.Property(x => x.LineNo).HasColumnName("line_no");
        builder.Property(x => x.Market).HasColumnName("market");
        builder.Property(x => x.Line).HasColumnName("line").HasColumnType("numeric");
        builder.Property(x => x.OverOdds).HasColumnName("over_odds").HasColumnType("numeric");
        builder.Property(x => x.UnderOdds).HasColumnName("under_odds").HasColumnType("numeric");
        builder.Property(x => x.Team1Odds).HasColumnName("team1_odds").HasColumnType("numeric");
        builder.Property(x => x.Team2Odds).HasColumnName("team2_odds").HasColumnType("numeric");
        builder.Property(x => x.HandicapSide).HasColumnName("handicap_side");
    }
}

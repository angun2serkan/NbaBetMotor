using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class HistoricalPlayerWindowRecordConfiguration : IEntityTypeConfiguration<HistoricalPlayerWindowRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalPlayerWindowRecord> b)
    {
        b.ToTable("historical_player_windows", "ml", t =>
        {
            t.HasCheckConstraint("historical_windows_size_check", "window_size IN (0,5,10,20)");
            t.HasCheckConstraint("historical_windows_half_life_check", "(window_size = 0 AND half_life IS NULL) OR (window_size > 0 AND half_life IS NOT NULL AND half_life = window_size)");
            t.HasCheckConstraint("historical_windows_counts_check", "games_observed >= 0 AND games_played >= 0 AND games_played <= games_observed AND games_participation_known >= 0 AND games_participation_known <= games_observed AND (window_size = 0 OR (games_observed <= window_size AND games_played <= window_size))");
            t.HasCheckConstraint("historical_windows_members_check", "(window_size = 0 AND played_game_ids IS NULL AND roster_game_ids IS NULL) OR (window_size > 0 AND ml.card_storage_ids_valid(played_game_ids,true) AND ml.card_storage_ids_valid(roster_game_ids,true) AND cardinality(played_game_ids) = games_played AND cardinality(roster_game_ids) = games_observed)");
            t.HasCheckConstraint("historical_windows_dates_check", "(games_observed = 0 AND first_observed_date IS NULL AND latest_observed_date IS NULL) OR (games_observed > 0 AND first_observed_date IS NOT NULL AND latest_observed_date IS NOT NULL AND first_observed_date <= latest_observed_date)");
            t.HasCheckConstraint("historical_windows_played_date_check", "(games_played = 0 AND latest_played_date IS NULL) OR (games_played > 0 AND latest_played_date IS NOT NULL)");
            t.HasCheckConstraint("historical_windows_support_check", HistoricalValueConfiguration.RatioSupport("participation", "starter_frequency", "h2_time_share"));
        });
        b.HasKey(x => new { x.PlayerDayId, x.WindowSize }).HasName("historical_player_windows_pkey");
        b.Property(x => x.PlayerDayId).HasColumnName("player_day_id");
        b.Property(x => x.WindowSize).HasColumnName("window_size");
        b.Property(x => x.HalfLife).HasColumnName("half_life");
        b.Property(x => x.GamesObserved).HasColumnName("games_observed");
        b.Property(x => x.GamesPlayed).HasColumnName("games_played");
        b.Property(x => x.GamesParticipationKnown).HasColumnName("games_participation_known");
        b.Property(x => x.FirstObservedDate).HasColumnName("first_observed_date");
        b.Property(x => x.LatestObservedDate).HasColumnName("latest_observed_date");
        b.Property(x => x.LatestPlayedDate).HasColumnName("latest_played_date");
        b.Property(x => x.PlayedGameIds).HasColumnName("played_game_ids");
        b.Property(x => x.RosterGameIds).HasColumnName("roster_game_ids");
        HistoricalValueConfiguration.Ratio(b.ComplexProperty(x => x.Participation), "participation");
        HistoricalValueConfiguration.Ratio(b.ComplexProperty(x => x.StarterFrequency), "starter_frequency");
        HistoricalValueConfiguration.Ratio(b.ComplexProperty(x => x.H2TimeShare), "h2_time_share");
        b.HasOne<HistoricalPlayerDayRecord>().WithMany().HasForeignKey(x => x.PlayerDayId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class HistoricalPlayerWindowHalfRecordConfiguration : IEntityTypeConfiguration<HistoricalPlayerWindowHalfRecord>
{
    public void Configure(EntityTypeBuilder<HistoricalPlayerWindowHalfRecord> b)
    {
        b.ToTable("historical_player_window_halves", "ml", t =>
        {
            t.HasCheckConstraint("historical_window_halves_scope_check", "scope IN ('H1','H2')");
            t.HasCheckConstraint("historical_window_halves_issues_check", "jsonb_typeof(issues_json) = 'array'");
            t.HasCheckConstraint("historical_window_halves_support_check", HistoricalValueConfiguration.RatioSupport(
                "fg2_attempt_share", "fg3_attempt_share", "ft_attempt_ratio", "efg", "ast_tov", "court_time_share",
                "team_fga_share", "team_fta_share", "team_fg3a_share", "ft_raw", "fg2_raw", "fg3_raw")
                + " AND " + string.Join(" AND ", HistoricalValueConfiguration.MetricPrefixes.Select(p => $"({p}_valid_games >= 0 AND {p}_missing_games >= 0 AND {p}_weight_sum >= 0 AND {p}_effective_games >= 0)")));
            t.HasCheckConstraint("historical_window_halves_prior_check", "ft_prior_attempts = 20 AND fg2_prior_attempts = 20 AND fg3_prior_attempts = 20");
        });
        b.HasKey(x => new { x.PlayerDayId, x.WindowSize, x.Scope }).HasName("historical_player_window_halves_pkey");
        b.Property(x => x.PlayerDayId).HasColumnName("player_day_id");
        b.Property(x => x.WindowSize).HasColumnName("window_size");
        b.Property(x => x.Scope).HasColumnName("scope");
        b.Property(x => x.IssuesJson).HasColumnName("issues_json").HasColumnType("jsonb").HasDefaultValue("[]");
        Metric(x => x.SecondsPlayed, "seconds_played");
        Metric(x => x.MinutesPlayed, "minutes_played");
        Metric(x => x.Fgm, "fgm"); Metric(x => x.Fga, "fga");
        Metric(x => x.Fg2m, "fg2m"); Metric(x => x.Fg2a, "fg2a");
        Metric(x => x.Fg3m, "fg3m"); Metric(x => x.Fg3a, "fg3a");
        Metric(x => x.Ftm, "ftm"); Metric(x => x.Fta, "fta");
        Metric(x => x.Orb, "orb"); Metric(x => x.Drb, "drb"); Metric(x => x.Trb, "trb");
        Metric(x => x.Ast, "ast"); Metric(x => x.Stl, "stl"); Metric(x => x.Blk, "blk");
        Metric(x => x.Tov, "tov"); Metric(x => x.Pf, "pf"); Metric(x => x.Pts, "pts");
        Metric(x => x.RosterMinutesPlayed, "roster_minutes_played");
        HistoricalValueConfiguration.Shooting(b.ComplexProperty(x => x.Ft), "ft");
        HistoricalValueConfiguration.Shooting(b.ComplexProperty(x => x.Fg2), "fg2");
        HistoricalValueConfiguration.Shooting(b.ComplexProperty(x => x.Fg3), "fg3");
        Ratio(x => x.Fg2AttemptShare, "fg2_attempt_share"); Ratio(x => x.Fg3AttemptShare, "fg3_attempt_share");
        Ratio(x => x.FtAttemptRatio, "ft_attempt_ratio"); Ratio(x => x.Efg, "efg"); Ratio(x => x.AstTov, "ast_tov");
        Ratio(x => x.CourtTimeShare, "court_time_share"); Ratio(x => x.TeamFgaShare, "team_fga_share");
        Ratio(x => x.TeamFtaShare, "team_fta_share"); Ratio(x => x.TeamFg3aShare, "team_fg3a_share");
        b.HasOne<HistoricalPlayerWindowRecord>().WithMany().HasForeignKey(x => new { x.PlayerDayId, x.WindowSize }).OnDelete(DeleteBehavior.Restrict);

        void Metric(Expression<Func<HistoricalPlayerWindowHalfRecord, HistoricalMetricValues?>> property, string prefix) =>
            HistoricalValueConfiguration.Metric(b.ComplexProperty(property), prefix);
        void Ratio(Expression<Func<HistoricalPlayerWindowHalfRecord, HistoricalRatioValues?>> property, string prefix) =>
            HistoricalValueConfiguration.Ratio(b.ComplexProperty(property), prefix);
    }
}

internal static class HistoricalValueConfiguration
{
    internal static readonly string[] MetricPrefixes = ["seconds_played", "minutes_played", "fgm", "fga", "fg2m", "fg2a", "fg3m", "fg3a", "ftm", "fta", "orb", "drb", "trb", "ast", "stl", "blk", "tov", "pf", "pts", "roster_minutes_played"];
    internal static string RatioSupport(params string[] prefixes) => string.Join(" AND ", prefixes.Select(p => $"({p}_valid_games >= 0 AND {p}_missing_games >= 0)"));

    internal static void Metric(ComplexPropertyBuilder<HistoricalMetricValues> b, string prefix)
    {
        b.IsRequired();
        b.Property(x => x.Total).HasColumnName(prefix + "_total").HasColumnType("numeric");
        b.Property(x => x.PerGame).HasColumnName(prefix + "_per_game").HasColumnType("numeric");
        b.Property(x => x.ValidGames).HasColumnName(prefix + "_valid_games");
        b.Property(x => x.MissingGames).HasColumnName(prefix + "_missing_games");
        b.Property(x => x.WeightedTotal).HasColumnName(prefix + "_weighted_total").HasColumnType("numeric");
        b.Property(x => x.WeightedPerGame).HasColumnName(prefix + "_weighted_per_game").HasColumnType("numeric");
        b.Property(x => x.WeightSum).HasColumnName(prefix + "_weight_sum").HasColumnType("numeric");
        b.Property(x => x.EffectiveGames).HasColumnName(prefix + "_effective_games").HasColumnType("numeric");
    }

    internal static void Ratio(ComplexPropertyBuilder<HistoricalRatioValues> b, string prefix)
    {
        b.IsRequired();
        b.Property(x => x.Value).HasColumnName(prefix + "_value").HasColumnType("numeric");
        b.Property(x => x.WeightedValue).HasColumnName(prefix + "_weighted_value").HasColumnType("numeric");
        b.Property(x => x.Numerator).HasColumnName(prefix + "_numerator").HasColumnType("numeric");
        b.Property(x => x.Denominator).HasColumnName(prefix + "_denominator").HasColumnType("numeric");
        b.Property(x => x.WeightedNumerator).HasColumnName(prefix + "_weighted_numerator").HasColumnType("numeric");
        b.Property(x => x.WeightedDenominator).HasColumnName(prefix + "_weighted_denominator").HasColumnType("numeric");
        b.Property(x => x.ValidGames).HasColumnName(prefix + "_valid_games");
        b.Property(x => x.MissingGames).HasColumnName(prefix + "_missing_games");
    }

    internal static void Shooting(ComplexPropertyBuilder<HistoricalShootingValues> b, string prefix)
    {
        b.IsRequired();
        Ratio(b.ComplexProperty(x => x.Raw), prefix + "_raw");
        b.Property(x => x.SmoothedValue).HasColumnName(prefix + "_smoothed_value").HasColumnType("numeric");
        b.Property(x => x.AnnualReference).HasColumnName(prefix + "_annual_reference").HasColumnType("numeric");
        b.Property(x => x.AnnualOnly).HasColumnName(prefix + "_annual_only");
        b.Property(x => x.MissingReason).HasColumnName(prefix + "_missing_reason");
        b.Property(x => x.PriorAttempts).HasColumnName(prefix + "_prior_attempts").HasColumnType("numeric");
    }
}

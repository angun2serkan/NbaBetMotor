using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class PlayerProfileCurvePointRecordConfiguration : IEntityTypeConfiguration<PlayerProfileCurvePointRecord>
{
    public void Configure(EntityTypeBuilder<PlayerProfileCurvePointRecord> builder)
    {
        builder.ToTable("player_profile_curve_points", "ml", table =>
        {
            table.HasCheckConstraint("player_profile_curve_points_kind_check", "kind IN ('annual','daily')");
            table.HasCheckConstraint("player_profile_curve_points_owner_check", "(kind = 'annual' AND annual_card_id IS NOT NULL AND daily_state_id IS NULL) OR (kind = 'daily' AND annual_card_id IS NULL AND daily_state_id IS NOT NULL)");
            table.HasCheckConstraint("player_profile_curve_points_scope_check", "scope IN ('H1','H2')");
            table.HasCheckConstraint("player_profile_curve_points_window_check", "window_size IS NULL OR window_size IN (5,10,20)");
            table.HasCheckConstraint("player_profile_curve_points_kind_nonempty_check", "btrim(kind) <> ''");
            table.HasCheckConstraint("player_profile_curve_points_year_check", "season_end_year BETWEEN 2 AND 9998");
            table.HasCheckConstraint("player_profile_curve_points_scope_nonempty_check", "btrim(scope) <> ''");
            table.HasCheckConstraint("player_profile_curve_points_metric_key_nonempty_check", "btrim(metric_key) <> ''");
            table.HasCheckConstraint("player_profile_curve_points_value_kind_nonempty_check", "btrim(value_kind) <> ''");
            table.HasCheckConstraint("player_profile_curve_points_support_json_check", "jsonb_typeof(support_json) = 'object'");
            table.HasCheckConstraint("player_profile_curve_points_semantic_key_nonempty_check", "btrim(semantic_key) <> ''");
        });
        builder.HasKey(x => x.CurvePointId).HasName("player_profile_curve_points_pkey");
        builder.Property(x => x.CurvePointId).HasColumnName("curve_point_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.Kind).HasColumnName("kind").HasColumnType("text").IsRequired().HasDefaultValue("annual");
        builder.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        builder.Property(x => x.SourceDate).HasColumnName("source_date").HasColumnType("date");
        builder.Property(x => x.AnnualCardId).HasColumnName("annual_card_id").HasColumnType("bigint");
        builder.Property(x => x.DailyStateId).HasColumnName("daily_state_id").HasColumnType("bigint");
        builder.Property(x => x.Scope).HasColumnName("scope").HasColumnType("text").IsRequired().HasDefaultValue("H1");
        builder.Property(x => x.MetricKey).HasColumnName("metric_key").HasColumnType("text").IsRequired();
        builder.Property(x => x.WindowSize).HasColumnName("window_size").HasColumnType("integer");
        builder.Property(x => x.ValueKind).HasColumnName("value_kind").HasColumnType("text").IsRequired();
        builder.Property(x => x.Value).HasColumnName("value").HasColumnType("numeric");
        builder.Property(x => x.SupportJson).HasColumnName("support_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("{}");
        builder.Property(x => x.SemanticKey).HasColumnName("semantic_key").HasColumnType("text").IsRequired();
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_profile_curve_points_player_fkey");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_profile_curve_points_season_fkey");
        builder.HasOne<PlayerSeasonCardRecord>().WithMany().HasForeignKey(x => x.AnnualCardId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_profile_curve_points_annual_card_fkey");
        builder.HasOne<PlayerDailyStateRecord>().WithMany().HasForeignKey(x => x.DailyStateId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_profile_curve_points_daily_state_fkey");
        builder.HasIndex(x => x.SemanticKey).IsUnique()
            .HasDatabaseName("player_profile_curve_points_semantic_key");
        builder.HasIndex(x => new { x.PlayerId, x.Kind, x.SeasonEndYear, x.SourceDate })
            .HasDatabaseName("player_profile_curve_points_player_date_idx");
        builder.HasIndex(x => x.AnnualCardId)
            .HasDatabaseName("player_profile_curve_points_annual_idx");
        builder.HasIndex(x => x.DailyStateId)
            .HasDatabaseName("player_profile_curve_points_daily_idx");
    }
}

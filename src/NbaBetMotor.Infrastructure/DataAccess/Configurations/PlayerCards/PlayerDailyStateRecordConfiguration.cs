using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class PlayerDailyStateRecordConfiguration : IEntityTypeConfiguration<PlayerDailyStateRecord>
{
    public void Configure(EntityTypeBuilder<PlayerDailyStateRecord> builder)
    {
        builder.ToTable("player_season_daily_states", "ml", table =>
        {
            table.HasCheckConstraint("player_season_daily_states_year_check", "season_end_year BETWEEN 2 AND 9998");
            table.HasCheckConstraint("player_season_daily_states_annual_dependency_hash_check", "annual_dependency_hash ~ '^[a-f0-9]{64}$'");
            table.HasCheckConstraint("player_season_daily_states_input_hash_check", "input_hash ~ '^[a-f0-9]{64}$'");
            table.HasCheckConstraint("player_season_daily_states_payload_json_check", "jsonb_typeof(payload_json) = 'object'");
            table.HasCheckConstraint("player_season_daily_states_result_hash_check", "result_hash ~ '^[a-f0-9]{64}$'");
            table.HasCheckConstraint("player_season_daily_states_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
        });
        builder.HasKey(x => x.StateId).HasName("player_season_daily_states_pkey");
        builder.Property(x => x.StateId).HasColumnName("state_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        builder.Property(x => x.AsOfDateExclusive).HasColumnName("as_of_date_exclusive").HasColumnType("date");
        builder.Property(x => x.SnapshotId).HasColumnName("snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ProfileId).HasColumnName("profile_id").HasColumnType("bigint");
        builder.Property(x => x.AnnualCardId).HasColumnName("annual_card_id").HasColumnType("bigint");
        builder.Property(x => x.AnnualDependencyHash).HasColumnName("annual_dependency_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.InputHash).HasColumnName("input_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("{}");
        builder.Property(x => x.ResultHash).HasColumnName("result_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.CalculatedAt).HasColumnName("calculated_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_season_daily_states_player_fkey");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_season_daily_states_season_fkey");
        builder.HasOne<CardInputSnapshotRecord>().WithMany().HasForeignKey(x => x.SnapshotId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_season_daily_states_snapshot_fkey");
        builder.HasOne<CardProfileRecord>().WithMany().HasForeignKey(x => x.ProfileId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_season_daily_states_profile_fkey");
        builder.HasOne<PlayerSeasonCardRecord>().WithMany().HasForeignKey(x => x.AnnualCardId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_season_daily_states_annual_card_fkey");
        builder.HasIndex(x => new { x.PlayerId, x.SeasonEndYear, x.AsOfDateExclusive, x.ProfileId, x.InputHash, x.AnnualDependencyHash }).IsUnique()
            .HasDatabaseName("player_season_daily_states_semantic_key");
        builder.HasIndex(x => x.SnapshotId)
            .HasDatabaseName("player_season_daily_states_snapshot_idx");
        builder.HasIndex(x => x.AnnualCardId)
            .HasDatabaseName("player_season_daily_states_annual_idx");
    }
}

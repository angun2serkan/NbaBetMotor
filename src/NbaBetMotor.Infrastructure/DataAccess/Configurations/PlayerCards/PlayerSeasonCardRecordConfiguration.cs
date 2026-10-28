using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class PlayerSeasonCardRecordConfiguration : IEntityTypeConfiguration<PlayerSeasonCardRecord>
{
    public void Configure(EntityTypeBuilder<PlayerSeasonCardRecord> builder)
    {
        builder.ToTable("player_season_cards", "ml", table =>
        {
            table.HasCheckConstraint("player_season_cards_year_check", "season_end_year BETWEEN 2 AND 9998");
            table.HasCheckConstraint("player_season_cards_input_hash_check", "input_hash ~ '^[a-f0-9]{64}$'");
            table.HasCheckConstraint("player_season_cards_payload_json_check", "jsonb_typeof(payload_json) = 'object'");
            table.HasCheckConstraint("player_season_cards_result_hash_check", "result_hash ~ '^[a-f0-9]{64}$'");
        });
        builder.HasKey(x => x.CardId).HasName("player_season_cards_pkey");
        builder.Property(x => x.CardId).HasColumnName("card_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        builder.Property(x => x.SnapshotId).HasColumnName("snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ProfileId).HasColumnName("profile_id").HasColumnType("bigint");
        builder.Property(x => x.InputHash).HasColumnName("input_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("{}");
        builder.Property(x => x.ResultHash).HasColumnName("result_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.CalculatedAt).HasColumnName("calculated_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_season_cards_player_fkey");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_season_cards_season_fkey");
        builder.HasOne<CardInputSnapshotRecord>().WithMany().HasForeignKey(x => x.SnapshotId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_season_cards_snapshot_fkey");
        builder.HasOne<CardProfileRecord>().WithMany().HasForeignKey(x => x.ProfileId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("player_season_cards_profile_fkey");
        builder.HasIndex(x => new { x.PlayerId, x.SeasonEndYear, x.ProfileId, x.InputHash }).IsUnique()
            .HasDatabaseName("player_season_cards_semantic_key");
        builder.HasIndex(x => x.SnapshotId)
            .HasDatabaseName("player_season_cards_snapshot_idx");
        builder.HasIndex(x => x.ProfileId)
            .HasDatabaseName("player_season_cards_profile_idx");
    }
}

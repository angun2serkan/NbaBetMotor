using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class CardInputRowRecordConfiguration : IEntityTypeConfiguration<CardInputRowRecord>
{
    public void Configure(EntityTypeBuilder<CardInputRowRecord> builder)
    {
        builder.ToTable("card_input_rows", "ml", table =>
        {
            table.HasCheckConstraint("card_input_rows_row_hash_check", "row_hash ~ '^[a-f0-9]{64}$'");
            table.HasCheckConstraint("card_input_rows_input_json_check", "jsonb_typeof(input_json) = 'object'");
            table.HasCheckConstraint("card_input_rows_provenance_json_check", "jsonb_typeof(provenance_json) = 'object'");
        });
        builder.HasKey(x => new { x.SnapshotId, x.PlayerId, x.GameId }).HasName("card_input_rows_pkey");
        builder.Property(x => x.SnapshotId).HasColumnName("snapshot_id").HasColumnType("bigint").ValueGeneratedNever();
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint").ValueGeneratedNever();
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint").ValueGeneratedNever();
        builder.Property(x => x.GameDate).HasColumnName("game_date").HasColumnType("date");
        builder.Property(x => x.FranchiseId).HasColumnName("franchise_id").HasColumnType("bigint");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.RowHash).HasColumnName("row_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.InputJson).HasColumnName("input_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("{}");
        builder.Property(x => x.ProvenanceJson).HasColumnName("provenance_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("{}");
        builder.HasOne<CardInputSnapshotRecord>().WithMany().HasForeignKey(x => x.SnapshotId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_input_rows_snapshot_fkey");
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_input_rows_player_fkey");
        builder.HasOne<Game>().WithMany().HasForeignKey(x => x.GameId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_input_rows_game_fkey");
        builder.HasOne<Franchise>().WithMany().HasForeignKey(x => x.FranchiseId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_input_rows_franchise_fkey");
        builder.HasOne<TeamSeason>().WithMany().HasForeignKey(x => x.TeamSeasonId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_input_rows_team_season_fkey");
        builder.HasIndex(x => new { x.SnapshotId, x.GameDate, x.PlayerId })
            .HasDatabaseName("card_input_rows_date_idx");
        builder.HasIndex(x => x.GameId)
            .HasDatabaseName("card_input_rows_game_idx");
        builder.HasIndex(x => x.TeamSeasonId)
            .HasDatabaseName("card_input_rows_team_idx");
    }
}

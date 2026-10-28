using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class CardPublicationItemRecordConfiguration : IEntityTypeConfiguration<CardPublicationItemRecord>
{
    public void Configure(EntityTypeBuilder<CardPublicationItemRecord> builder)
    {
        builder.ToTable("card_publication_items", "ml", table =>
        {
            table.HasCheckConstraint("card_publication_items_result_check", "(annual_card_id IS NOT NULL) <> (daily_state_id IS NOT NULL)");
        });
        builder.HasKey(x => new { x.PublicationId, x.PlayerId }).HasName("card_publication_items_pkey");
        builder.Property(x => x.PublicationId).HasColumnName("publication_id").HasColumnType("bigint").ValueGeneratedNever();
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint").ValueGeneratedNever();
        builder.Property(x => x.AnnualCardId).HasColumnName("annual_card_id").HasColumnType("bigint");
        builder.Property(x => x.DailyStateId).HasColumnName("daily_state_id").HasColumnType("bigint");
        builder.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.PublicationId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publication_items_publication_fkey");
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publication_items_player_fkey");
        builder.HasOne<PlayerSeasonCardRecord>().WithMany().HasForeignKey(x => x.AnnualCardId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publication_items_annual_card_fkey");
        builder.HasOne<PlayerDailyStateRecord>().WithMany().HasForeignKey(x => x.DailyStateId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publication_items_daily_state_fkey");
        builder.HasIndex(x => x.AnnualCardId)
            .HasDatabaseName("card_publication_items_annual_idx");
        builder.HasIndex(x => x.DailyStateId)
            .HasDatabaseName("card_publication_items_daily_idx");
    }
}

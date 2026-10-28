using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class CardRunItemRecordConfiguration : IEntityTypeConfiguration<CardRunItemRecord>
{
    public void Configure(EntityTypeBuilder<CardRunItemRecord> builder)
    {
        builder.ToTable("card_run_items", "ml", table =>
        {
            table.HasCheckConstraint("card_run_items_status_check", "status IN ('queued','running','succeeded','failed')");
            table.HasCheckConstraint("card_run_items_result_check", "annual_card_id IS NULL OR daily_state_id IS NULL");
            table.HasCheckConstraint("card_run_items_success_result_check", "status <> 'succeeded' OR ((annual_card_id IS NOT NULL) <> (daily_state_id IS NOT NULL))");
            table.HasCheckConstraint("card_run_items_status_nonempty_check", "btrim(status) <> ''");
        });
        builder.HasKey(x => new { x.RunId, x.PlayerId }).HasName("card_run_items_pkey");
        builder.Property(x => x.RunId).HasColumnName("run_id").HasColumnType("bigint").ValueGeneratedNever();
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint").ValueGeneratedNever();
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired().HasDefaultValue("queued");
        builder.Property(x => x.AnnualCardId).HasColumnName("annual_card_id").HasColumnType("bigint");
        builder.Property(x => x.DailyStateId).HasColumnName("daily_state_id").HasColumnType("bigint");
        builder.Property(x => x.ErrorCode).HasColumnName("error_code").HasColumnType("text");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasOne<CardGenerationRunRecord>().WithMany().HasForeignKey(x => x.RunId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_run_items_run_fkey");
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_run_items_player_fkey");
        builder.HasOne<PlayerSeasonCardRecord>().WithMany().HasForeignKey(x => x.AnnualCardId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_run_items_annual_card_fkey");
        builder.HasOne<PlayerDailyStateRecord>().WithMany().HasForeignKey(x => x.DailyStateId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_run_items_daily_state_fkey");
        builder.HasIndex(x => new { x.RunId, x.Status })
            .HasDatabaseName("card_run_items_status_idx");
        builder.HasIndex(x => x.AnnualCardId)
            .HasDatabaseName("card_run_items_annual_idx");
        builder.HasIndex(x => x.DailyStateId)
            .HasDatabaseName("card_run_items_daily_idx");
    }
}

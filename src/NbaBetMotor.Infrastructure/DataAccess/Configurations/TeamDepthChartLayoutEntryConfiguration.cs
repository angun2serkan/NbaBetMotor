using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamDepthChartLayoutEntryConfiguration : IEntityTypeConfiguration<TeamDepthChartLayoutEntry>
{
    public void Configure(EntityTypeBuilder<TeamDepthChartLayoutEntry> builder)
    {
        builder.ToTable("team_depth_chart_layout_entries", "nba", table =>
        {
            table.HasCheckConstraint("team_depth_chart_layout_entries_card_check", "card_id <> '00000000-0000-0000-0000-000000000000'::uuid");
            table.HasCheckConstraint("team_depth_chart_layout_entries_position_check", "position_code IN ('PG','SG','SF','PF','C')");
            table.HasCheckConstraint("team_depth_chart_layout_entries_order_check", "display_order > 0");
        });
        builder.HasKey(x => new { x.RevisionId, x.CardId }).HasName("team_depth_chart_layout_entries_pkey");
        builder.Property(x => x.RevisionId).HasColumnName("revision_id").HasColumnType("bigint");
        builder.Property(x => x.CardId).HasColumnName("card_id").HasColumnType("uuid").ValueGeneratedNever();
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.PositionCode).HasColumnName("position_code").HasColumnType("text").IsRequired();
        builder.Property(x => x.DisplayOrder).HasColumnName("display_order").HasColumnType("integer");
        builder.HasOne<TeamDepthChartLayoutRevision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("team_depth_chart_layout_entries_revision_fkey");
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.NoAction)
            .HasConstraintName("team_depth_chart_layout_entries_player_fkey");
        builder.HasIndex(x => new { x.RevisionId, x.PositionCode, x.DisplayOrder }).IsUnique()
            .HasDatabaseName("team_depth_chart_layout_entries_position_order_key");
    }
}

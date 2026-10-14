using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class BoxScoreWarningConfiguration : IEntityTypeConfiguration<BoxScoreWarning>
{
    public void Configure(EntityTypeBuilder<BoxScoreWarning> builder)
    {
        builder.ToTable("box_score_warnings", "nba", table =>
        {
            table.HasCheckConstraint("box_score_warnings_subject_check",
                "(dataset IN ('player_basic','player_advanced') AND player_id IS NOT NULL) OR (dataset IN ('team_basic','team_advanced') AND player_id IS NULL)");
        });
        builder.HasKey(x => x.WarningId).HasName("box_score_warnings_pkey");
        builder.Property(x => x.WarningId).HasColumnName("warning_id").UseIdentityAlwaysColumn();
        builder.Property(x => x.GameId).HasColumnName("game_id");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id");
        builder.Property(x => x.PlayerId).HasColumnName("player_id");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no");
        builder.Property(x => x.Dataset).HasColumnName("dataset").IsRequired();
        builder.Property(x => x.Statistic).HasColumnName("statistic").IsRequired();
        builder.Property(x => x.SourceStatistic).HasColumnName("source_statistic").IsRequired();
        builder.Property(x => x.RawValue).HasColumnName("raw_value").IsRequired();
        builder.Property(x => x.Reason).HasColumnName("reason").IsRequired();
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id");
        builder.HasOne<GameScope>().WithMany().HasForeignKey(x => new { x.GameId, x.ScopeNo })
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("box_score_warnings_scope_fk");
        builder.HasOne<GameTeam>().WithMany().HasForeignKey(x => new { x.GameId, x.TeamSeasonId })
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("box_score_warnings_team_fk");
        builder.HasOne<GamePlayer>().WithMany().HasForeignKey(x => new { x.GameId, x.PlayerId })
            .OnDelete(DeleteBehavior.Cascade).HasConstraintName("box_score_warnings_player_fk");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.SourceSnapshotId)
            .OnDelete(DeleteBehavior.NoAction).HasConstraintName("box_score_warnings_snapshot_fk");
        builder.HasIndex(x => new { x.GameId, x.ScopeNo, x.TeamSeasonId }).HasDatabaseName("box_score_warnings_game_scope_idx");
    }
}

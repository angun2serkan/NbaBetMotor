using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class LineScoreConfiguration : IEntityTypeConfiguration<LineScore>
{
    public void Configure(EntityTypeBuilder<LineScore> builder)
    {
        builder.ToTable("line_scores", "nba", table =>
        {
            table.HasCheckConstraint("line_scores_scope_no_check", "(scope_no > 0)");
        });
        builder.HasKey(x => new { x.GameId, x.TeamSeasonId, x.ScopeNo }).HasName("line_scores_pkey");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property(x => x.Pts).HasColumnName("pts").HasColumnType("nba.stat_count");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
        builder.HasOne<GameScope>().WithMany().HasForeignKey(x => new { x.GameId, x.ScopeNo }).HasPrincipalKey(x => new { x.GameId, x.ScopeNo }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("line_scores_game_id_scope_no_fkey");
        builder.HasOne<GameTeam>().WithMany().HasForeignKey(x => new { x.GameId, x.TeamSeasonId }).HasPrincipalKey(x => new { x.GameId, x.TeamSeasonId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("line_scores_game_id_team_season_id_fkey");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.SourceSnapshotId).HasPrincipalKey(x => x.SnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("line_scores_source_snapshot_id_fkey");
    }
}

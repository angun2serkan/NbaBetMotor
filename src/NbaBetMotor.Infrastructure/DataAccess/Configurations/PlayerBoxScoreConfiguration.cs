using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class PlayerBoxScoreConfiguration : IEntityTypeConfiguration<PlayerBoxScore>
{
    public void Configure(EntityTypeBuilder<PlayerBoxScore> builder)
    {
        builder.ToTable("player_box_scores", "nba", table =>
        {
            table.HasCheckConstraint("player_box_scores_check", "((fgm)::integer <= (fga)::integer)");
            table.HasCheckConstraint("player_box_scores_check1", "((fg3m)::integer <= (fg3a)::integer)");
            table.HasCheckConstraint("player_box_scores_check2", "((fg3m)::integer <= (fgm)::integer)");
            table.HasCheckConstraint("player_box_scores_check3", "((fg3a)::integer <= (fga)::integer)");
            table.HasCheckConstraint("player_box_scores_check4", "((ftm)::integer <= (fta)::integer)");
            table.HasCheckConstraint("player_box_scores_check5", "(((fgm)::integer - (fg3m)::integer) <= ((fga)::integer - (fg3a)::integer))");
        });
        builder.HasKey(x => new { x.GameId, x.PlayerId, x.ScopeNo }).HasName("player_box_scores_pkey");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property(x => x.ParticipatedInScope).HasColumnName("participated_in_scope").HasColumnType("boolean");
        builder.Property(x => x.SecondsPlayed).HasColumnName("seconds_played").HasColumnType("nba.stat_count");
        builder.Property(x => x.Fgm).HasColumnName("fgm").HasColumnType("nba.stat_count");
        builder.Property(x => x.Fga).HasColumnName("fga").HasColumnType("nba.stat_count");
        builder.Property(x => x.Fg3m).HasColumnName("fg3m").HasColumnType("nba.stat_count");
        builder.Property(x => x.Fg3a).HasColumnName("fg3a").HasColumnType("nba.stat_count");
        builder.Property(x => x.Ftm).HasColumnName("ftm").HasColumnType("nba.stat_count");
        builder.Property(x => x.Fta).HasColumnName("fta").HasColumnType("nba.stat_count");
        builder.Property(x => x.Orb).HasColumnName("orb").HasColumnType("nba.stat_count");
        builder.Property(x => x.Drb).HasColumnName("drb").HasColumnType("nba.stat_count");
        builder.Property(x => x.Trb).HasColumnName("trb").HasColumnType("nba.stat_count");
        builder.Property(x => x.Ast).HasColumnName("ast").HasColumnType("nba.stat_count");
        builder.Property(x => x.Stl).HasColumnName("stl").HasColumnType("nba.stat_count");
        builder.Property(x => x.Blk).HasColumnName("blk").HasColumnType("nba.stat_count");
        builder.Property(x => x.Tov).HasColumnName("tov").HasColumnType("nba.stat_count");
        builder.Property(x => x.Pf).HasColumnName("pf").HasColumnType("nba.stat_count");
        builder.Property(x => x.Pts).HasColumnName("pts").HasColumnType("nba.stat_count");
        builder.Property(x => x.PlusMinus).HasColumnName("plus_minus").HasColumnType("integer");
        builder.Property(x => x.GameScore).HasColumnName("game_score").HasColumnType("numeric(10,3)");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
        builder.HasOne<GameScope>().WithMany().HasForeignKey(x => new { x.GameId, x.ScopeNo }).HasPrincipalKey(x => new { x.GameId, x.ScopeNo }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("player_box_scores_game_id_scope_no_fkey");
        builder.HasOne<GamePlayer>().WithMany().HasForeignKey(x => new { x.GameId, x.TeamSeasonId, x.PlayerId }).HasPrincipalKey(x => new { x.GameId, x.TeamSeasonId, x.PlayerId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("player_box_scores_game_id_team_season_id_player_id_fkey");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.SourceSnapshotId).HasPrincipalKey(x => x.SnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("player_box_scores_source_snapshot_id_fkey");
        builder.HasIndex(x => new { x.PlayerId, x.ScopeNo, x.GameId }).HasDatabaseName("player_box_scores_player_scope_idx");
    }
}

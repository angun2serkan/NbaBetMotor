using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class PlayerBoxScoreAdvancedConfiguration : IEntityTypeConfiguration<PlayerBoxScoreAdvanced>
{
    public void Configure(EntityTypeBuilder<PlayerBoxScoreAdvanced> builder)
    {
        builder.ToTable("player_box_score_advanced", "nba");
        builder.HasKey(x => new { x.GameId, x.PlayerId, x.ScopeNo }).HasName("player_box_score_advanced_pkey");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property(x => x.TsRatio).HasColumnName("ts_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.EfgRatio).HasColumnName("efg_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.ThreePaRate).HasColumnName("three_pa_rate").HasColumnType("nba.stat_ratio");
        builder.Property(x => x.FtRate).HasColumnName("ft_rate").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.OrbRatio).HasColumnName("orb_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.DrbRatio).HasColumnName("drb_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.TrbRatio).HasColumnName("trb_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.AstRatio).HasColumnName("ast_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.StlRatio).HasColumnName("stl_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.BlkRatio).HasColumnName("blk_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.TovRatio).HasColumnName("tov_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.UsgRatio).HasColumnName("usg_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.OffensiveRating).HasColumnName("offensive_rating").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.DefensiveRating).HasColumnName("defensive_rating").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.Bpm).HasColumnName("bpm").HasColumnType("numeric(12,6)");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
        builder.HasOne<PlayerBoxScore>().WithMany().HasForeignKey(x => new { x.GameId, x.PlayerId, x.ScopeNo }).HasPrincipalKey(x => new { x.GameId, x.PlayerId, x.ScopeNo }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("player_box_score_advanced_game_id_player_id_scope_no_fkey");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.SourceSnapshotId).HasPrincipalKey(x => x.SnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("player_box_score_advanced_source_snapshot_id_fkey");
    }
}

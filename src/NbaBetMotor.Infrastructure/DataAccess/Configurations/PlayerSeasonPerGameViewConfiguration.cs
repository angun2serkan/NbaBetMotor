using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class PlayerSeasonPerGameViewConfiguration : IEntityTypeConfiguration<PlayerSeasonPerGameView>
{
    public void Configure(EntityTypeBuilder<PlayerSeasonPerGameView> builder)
    {
        builder.HasNoKey();
        builder.ToView("v_player_season_per_game", "nba");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonLabel).HasColumnName("season_label").HasColumnType("text");
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.BrefPlayerId).HasColumnName("bref_player_id").HasColumnType("text");
        builder.Property(x => x.FullName).HasColumnName("full_name").HasColumnType("text");
        builder.Property(x => x.GamesPlayed).HasColumnName("games_played").HasColumnType("bigint");
        builder.Property(x => x.GamesWithBasicBoxscore).HasColumnName("games_with_basic_boxscore").HasColumnType("bigint");
        builder.Property(x => x.GamesMissingBasicBoxscore).HasColumnName("games_missing_basic_boxscore").HasColumnType("bigint");
        builder.Property(x => x.AllBasicRowsPresent).HasColumnName("all_basic_rows_present").HasColumnType("boolean");
        builder.Property(x => x.GamesStarted).HasColumnName("games_started").HasColumnType("bigint");
        builder.Property(x => x.SecondsPlayed).HasColumnName("seconds_played").HasColumnType("bigint");
        builder.Property(x => x.Fgm).HasColumnName("fgm").HasColumnType("bigint");
        builder.Property(x => x.Fga).HasColumnName("fga").HasColumnType("bigint");
        builder.Property(x => x.Fg3m).HasColumnName("fg3m").HasColumnType("bigint");
        builder.Property(x => x.Fg3a).HasColumnName("fg3a").HasColumnType("bigint");
        builder.Property(x => x.Ftm).HasColumnName("ftm").HasColumnType("bigint");
        builder.Property(x => x.Fta).HasColumnName("fta").HasColumnType("bigint");
        builder.Property(x => x.Orb).HasColumnName("orb").HasColumnType("bigint");
        builder.Property(x => x.Drb).HasColumnName("drb").HasColumnType("bigint");
        builder.Property(x => x.Trb).HasColumnName("trb").HasColumnType("bigint");
        builder.Property(x => x.Ast).HasColumnName("ast").HasColumnType("bigint");
        builder.Property(x => x.Stl).HasColumnName("stl").HasColumnType("bigint");
        builder.Property(x => x.Blk).HasColumnName("blk").HasColumnType("bigint");
        builder.Property(x => x.Tov).HasColumnName("tov").HasColumnType("bigint");
        builder.Property(x => x.Pf).HasColumnName("pf").HasColumnType("bigint");
        builder.Property(x => x.Pts).HasColumnName("pts").HasColumnType("bigint");
        builder.Property(x => x.PlusMinus).HasColumnName("plus_minus").HasColumnType("bigint");
        builder.Property(x => x.FgPct).HasColumnName("fg_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg3Pct).HasColumnName("fg3_pct").HasColumnType("numeric");
        builder.Property(x => x.FtPct).HasColumnName("ft_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg2m).HasColumnName("fg2m").HasColumnType("bigint");
        builder.Property(x => x.Fg2a).HasColumnName("fg2a").HasColumnType("bigint");
        builder.Property(x => x.Fg2Pct).HasColumnName("fg2_pct").HasColumnType("numeric");
        builder.Property(x => x.EfgPct).HasColumnName("efg_pct").HasColumnType("numeric");
        builder.Property(x => x.MinutesPerGame).HasColumnName("minutes_per_game").HasColumnType("numeric");
        builder.Property(x => x.FgmPerGame).HasColumnName("fgm_per_game").HasColumnType("numeric");
        builder.Property(x => x.FgaPerGame).HasColumnName("fga_per_game").HasColumnType("numeric");
        builder.Property(x => x.Fg3mPerGame).HasColumnName("fg3m_per_game").HasColumnType("numeric");
        builder.Property(x => x.Fg3aPerGame).HasColumnName("fg3a_per_game").HasColumnType("numeric");
        builder.Property(x => x.FtmPerGame).HasColumnName("ftm_per_game").HasColumnType("numeric");
        builder.Property(x => x.FtaPerGame).HasColumnName("fta_per_game").HasColumnType("numeric");
        builder.Property(x => x.OrbPerGame).HasColumnName("orb_per_game").HasColumnType("numeric");
        builder.Property(x => x.DrbPerGame).HasColumnName("drb_per_game").HasColumnType("numeric");
        builder.Property(x => x.TrbPerGame).HasColumnName("trb_per_game").HasColumnType("numeric");
        builder.Property(x => x.AstPerGame).HasColumnName("ast_per_game").HasColumnType("numeric");
        builder.Property(x => x.StlPerGame).HasColumnName("stl_per_game").HasColumnType("numeric");
        builder.Property(x => x.BlkPerGame).HasColumnName("blk_per_game").HasColumnType("numeric");
        builder.Property(x => x.TovPerGame).HasColumnName("tov_per_game").HasColumnType("numeric");
        builder.Property(x => x.PfPerGame).HasColumnName("pf_per_game").HasColumnType("numeric");
        builder.Property(x => x.PtsPerGame).HasColumnName("pts_per_game").HasColumnType("numeric");
    }
}

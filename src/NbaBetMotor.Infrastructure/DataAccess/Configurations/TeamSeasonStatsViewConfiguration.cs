using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamSeasonStatsViewConfiguration : IEntityTypeConfiguration<TeamSeasonStatsView>
{
    public void Configure(EntityTypeBuilder<TeamSeasonStatsView> builder)
    {
        builder.HasNoKey();
        builder.ToView("v_team_season_stats", "nba");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonLabel).HasColumnName("season_label").HasColumnType("text");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.TeamName).HasColumnName("team_name").HasColumnType("text");
        builder.Property(x => x.TeamCode).HasColumnName("team_code").HasColumnType("text");
        builder.Property(x => x.GamesPlayed).HasColumnName("games_played").HasColumnType("bigint");
        builder.Property(x => x.GamesWithKnownResult).HasColumnName("games_with_known_result").HasColumnType("bigint");
        builder.Property(x => x.Wins).HasColumnName("wins").HasColumnType("bigint");
        builder.Property(x => x.Losses).HasColumnName("losses").HasColumnType("bigint");
        builder.Property(x => x.GamesWithBasicBoxscore).HasColumnName("games_with_basic_boxscore").HasColumnType("bigint");
        builder.Property(x => x.GamesMissingBasicBoxscore).HasColumnName("games_missing_basic_boxscore").HasColumnType("bigint");
        builder.Property(x => x.AllBasicRowsPresent).HasColumnName("all_basic_rows_present").HasColumnType("boolean");
        builder.Property(x => x.PointsFor).HasColumnName("points_for").HasColumnType("numeric");
        builder.Property(x => x.PointsAgainst).HasColumnName("points_against").HasColumnType("numeric");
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
        builder.Property(x => x.WinPctKnownResults).HasColumnName("win_pct_known_results").HasColumnType("numeric");
        builder.Property(x => x.PointsForPerGame).HasColumnName("points_for_per_game").HasColumnType("numeric");
        builder.Property(x => x.PointsAgainstPerGame).HasColumnName("points_against_per_game").HasColumnType("numeric");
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
        builder.Property(x => x.FgPct).HasColumnName("fg_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg3Pct).HasColumnName("fg3_pct").HasColumnType("numeric");
        builder.Property(x => x.FtPct).HasColumnName("ft_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg2m).HasColumnName("fg2m").HasColumnType("bigint");
        builder.Property(x => x.Fg2a).HasColumnName("fg2a").HasColumnType("bigint");
        builder.Property(x => x.Fg2Pct).HasColumnName("fg2_pct").HasColumnType("numeric");
        builder.Property(x => x.EfgPct).HasColumnName("efg_pct").HasColumnType("numeric");
    }
}

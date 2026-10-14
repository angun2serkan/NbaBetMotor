using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamSeasonPeriodStatsViewConfiguration : IEntityTypeConfiguration<TeamSeasonPeriodStatsView>
{
    public void Configure(EntityTypeBuilder<TeamSeasonPeriodStatsView> builder)
    {
        builder.HasNoKey();
        builder.ToView("v_team_season_period_stats", "nba");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonLabel).HasColumnName("season_label").HasColumnType("text");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.TeamName).HasColumnName("team_name").HasColumnType("text");
        builder.Property(x => x.TeamCode).HasColumnName("team_code").HasColumnType("text");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property(x => x.ScopeLabel).HasColumnName("scope_label").HasColumnType("text");
        builder.Property(x => x.GamesWithThisPeriod).HasColumnName("games_with_this_period").HasColumnType("bigint");
        builder.Property(x => x.BasicRowsAvailable).HasColumnName("basic_rows_available").HasColumnType("bigint");
        builder.Property(x => x.LineScoreRowsAvailable).HasColumnName("line_score_rows_available").HasColumnType("bigint");
        builder.Property(x => x.PeriodsWithKnownScore).HasColumnName("periods_with_known_score").HasColumnType("bigint");
        builder.Property(x => x.TotalScore).HasColumnName("total_score").HasColumnType("bigint");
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
        builder.Property(x => x.ScorePerPeriod).HasColumnName("score_per_period").HasColumnType("numeric");
        builder.Property(x => x.BoxscorePtsPerPeriod).HasColumnName("boxscore_pts_per_period").HasColumnType("numeric");
        builder.Property(x => x.FgPct).HasColumnName("fg_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg3Pct).HasColumnName("fg3_pct").HasColumnType("numeric");
        builder.Property(x => x.FtPct).HasColumnName("ft_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg2m).HasColumnName("fg2m").HasColumnType("bigint");
        builder.Property(x => x.Fg2a).HasColumnName("fg2a").HasColumnType("bigint");
        builder.Property(x => x.Fg2Pct).HasColumnName("fg2_pct").HasColumnType("numeric");
        builder.Property(x => x.EfgPct).HasColumnName("efg_pct").HasColumnType("numeric");
    }
}

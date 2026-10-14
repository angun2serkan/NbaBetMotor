using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamGameBoxscoreViewConfiguration : IEntityTypeConfiguration<TeamGameBoxscoreView>
{
    public void Configure(EntityTypeBuilder<TeamGameBoxscoreView> builder)
    {
        builder.HasNoKey();
        builder.ToView("v_team_game_boxscore", "nba");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonLabel).HasColumnName("season_label").HasColumnType("text");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.GameDate).HasColumnName("game_date").HasColumnType("date");
        builder.Property(x => x.BrefGameId).HasColumnName("bref_game_id").HasColumnType("text");
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasColumnType("text");
        builder.Property(x => x.OvertimeCount).HasColumnName("overtime_count").HasColumnType("nba.stat_count");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.TeamName).HasColumnName("team_name").HasColumnType("text");
        builder.Property(x => x.TeamCode).HasColumnName("team_code").HasColumnType("text");
        builder.Property(x => x.Side).HasColumnName("side").HasColumnType("text");
        builder.Property(x => x.OpponentTeamSeasonId).HasColumnName("opponent_team_season_id").HasColumnType("bigint");
        builder.Property(x => x.OpponentName).HasColumnName("opponent_name").HasColumnType("text");
        builder.Property(x => x.NeutralSite).HasColumnName("neutral_site").HasColumnType("boolean");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property(x => x.Score).HasColumnName("score").HasColumnType("bigint");
        builder.Property(x => x.OpponentScore).HasColumnName("opponent_score").HasColumnType("bigint");
        builder.Property(x => x.HasKnownFinalResult).HasColumnName("has_known_final_result").HasColumnType("boolean");
        builder.Property(x => x.Won).HasColumnName("won").HasColumnType("boolean");
        builder.Property(x => x.HasBasicBoxscore).HasColumnName("has_basic_boxscore").HasColumnType("boolean");
        builder.Property(x => x.BasicCoverageState).HasColumnName("basic_coverage_state").HasColumnType("text");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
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
        builder.Property(x => x.FgPct).HasColumnName("fg_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg3Pct).HasColumnName("fg3_pct").HasColumnType("numeric");
        builder.Property(x => x.FtPct).HasColumnName("ft_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg2m).HasColumnName("fg2m").HasColumnType("integer");
        builder.Property(x => x.Fg2a).HasColumnName("fg2a").HasColumnType("integer");
        builder.Property(x => x.Fg2Pct).HasColumnName("fg2_pct").HasColumnType("numeric");
        builder.Property(x => x.EfgPct).HasColumnName("efg_pct").HasColumnType("numeric");
        builder.Property(x => x.SourcePace).HasColumnName("source_pace").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.SourceEfgRatio).HasColumnName("source_efg_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.SourceTovRatio).HasColumnName("source_tov_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.SourceOrbRatio).HasColumnName("source_orb_ratio").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.SourceFtPerFga).HasColumnName("source_ft_per_fga").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.SourceOffensiveRating).HasColumnName("source_offensive_rating").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.SourceDefensiveRating).HasColumnName("source_defensive_rating").HasColumnType("nba.nonnegative_numeric");
        builder.Property(x => x.SourcePossessionsEstimate).HasColumnName("source_possessions_estimate").HasColumnType("nba.nonnegative_numeric");
    }
}

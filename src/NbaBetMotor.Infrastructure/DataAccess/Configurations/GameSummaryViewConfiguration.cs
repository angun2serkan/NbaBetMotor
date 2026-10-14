using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class GameSummaryViewConfiguration : IEntityTypeConfiguration<GameSummaryView>
{
    public void Configure(EntityTypeBuilder<GameSummaryView> builder)
    {
        builder.HasNoKey();
        builder.ToView("v_game_summary", "nba");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.BrefGameId).HasColumnName("bref_game_id").HasColumnType("text");
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasColumnType("text");
        builder.Property(x => x.GameDate).HasColumnName("game_date").HasColumnType("date");
        builder.Property(x => x.ScheduledStartAt).HasColumnName("scheduled_start_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.SourceStartTimeText).HasColumnName("source_start_time_text").HasColumnType("text");
        builder.Property(x => x.SourceStartTimezone).HasColumnName("source_start_timezone").HasColumnType("text");
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text");
        builder.Property(x => x.GameType).HasColumnName("game_type").HasColumnType("text");
        builder.Property(x => x.CountsTowardRegularSeason).HasColumnName("counts_toward_regular_season").HasColumnType("boolean");
        builder.Property(x => x.NeutralSite).HasColumnName("neutral_site").HasColumnType("boolean");
        builder.Property(x => x.VenueId).HasColumnName("venue_id").HasColumnType("bigint");
        builder.Property(x => x.Attendance).HasColumnName("attendance").HasColumnType("nba.stat_count");
        builder.Property(x => x.ElapsedSeconds).HasColumnName("elapsed_seconds").HasColumnType("nba.stat_count");
        builder.Property(x => x.OvertimeCount).HasColumnName("overtime_count").HasColumnType("nba.stat_count");
        builder.Property(x => x.Notes).HasColumnName("notes").HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.StartYear).HasColumnName("start_year").HasColumnType("smallint");
        builder.Property(x => x.EndYear).HasColumnName("end_year").HasColumnType("smallint");
        builder.Property(x => x.Label).HasColumnName("label").HasColumnType("text");
        builder.Property(x => x.HomeTeamSeasonId).HasColumnName("home_team_season_id").HasColumnType("bigint");
        builder.Property(x => x.HomeReportedScore).HasColumnName("home_reported_score").HasColumnType("nba.stat_count");
        builder.Property(x => x.HomeTeamName).HasColumnName("home_team_name").HasColumnType("text");
        builder.Property(x => x.HomeTeamCode).HasColumnName("home_team_code").HasColumnType("text");
        builder.Property(x => x.AwayTeamSeasonId).HasColumnName("away_team_season_id").HasColumnType("bigint");
        builder.Property(x => x.AwayReportedScore).HasColumnName("away_reported_score").HasColumnType("nba.stat_count");
        builder.Property(x => x.AwayTeamName).HasColumnName("away_team_name").HasColumnType("text");
        builder.Property(x => x.AwayTeamCode).HasColumnName("away_team_code").HasColumnType("text");
        builder.Property(x => x.VenueName).HasColumnName("venue_name").HasColumnType("text");
        builder.Property(x => x.VenueCity).HasColumnName("venue_city").HasColumnType("text");
        builder.Property(x => x.HomeBoxscorePts).HasColumnName("home_boxscore_pts").HasColumnType("nba.stat_count");
        builder.Property(x => x.AwayBoxscorePts).HasColumnName("away_boxscore_pts").HasColumnType("nba.stat_count");
        builder.Property(x => x.HomeLineScorePts).HasColumnName("home_line_score_pts").HasColumnType("bigint");
        builder.Property(x => x.AwayLineScorePts).HasColumnName("away_line_score_pts").HasColumnType("bigint");
        builder.Property(x => x.HomeScore).HasColumnName("home_score").HasColumnType("bigint");
        builder.Property(x => x.AwayScore).HasColumnName("away_score").HasColumnType("bigint");
        builder.Property(x => x.HomeScoreSource).HasColumnName("home_score_source").HasColumnType("text");
        builder.Property(x => x.AwayScoreSource).HasColumnName("away_score_source").HasColumnType("text");
        builder.Property(x => x.HasKnownFinalResult).HasColumnName("has_known_final_result").HasColumnType("boolean");
        builder.Property(x => x.WinnerTeamSeasonId).HasColumnName("winner_team_season_id").HasColumnType("bigint");
        builder.Property(x => x.LoserTeamSeasonId).HasColumnName("loser_team_season_id").HasColumnType("bigint");
        builder.Property(x => x.TotalScore).HasColumnName("total_score").HasColumnType("bigint");
        builder.Property(x => x.ScoreMargin).HasColumnName("score_margin").HasColumnType("bigint");
    }
}

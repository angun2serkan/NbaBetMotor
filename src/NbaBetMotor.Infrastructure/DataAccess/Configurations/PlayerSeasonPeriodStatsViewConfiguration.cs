using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class PlayerSeasonPeriodStatsViewConfiguration : IEntityTypeConfiguration<PlayerSeasonPeriodStatsView>
{
    public void Configure(EntityTypeBuilder<PlayerSeasonPeriodStatsView> builder)
    {
        builder.HasNoKey();
        builder.ToView("v_player_season_period_stats", "nba");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonLabel).HasColumnName("season_label").HasColumnType("text");
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.BrefPlayerId).HasColumnName("bref_player_id").HasColumnType("text");
        builder.Property(x => x.FullName).HasColumnName("full_name").HasColumnType("text");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property(x => x.ScopeLabel).HasColumnName("scope_label").HasColumnType("text");
        builder.Property(x => x.GameAppearancesWithThisPeriod).HasColumnName("game_appearances_with_this_period").HasColumnType("bigint");
        builder.Property(x => x.BoxscoreRowsAvailable).HasColumnName("boxscore_rows_available").HasColumnType("bigint");
        builder.Property(x => x.BoxscoreRowsMissing).HasColumnName("boxscore_rows_missing").HasColumnType("bigint");
        builder.Property(x => x.ObservedPeriodAppearances).HasColumnName("observed_period_appearances").HasColumnType("bigint");
        builder.Property(x => x.ObservedPeriodNonappearances).HasColumnName("observed_period_nonappearances").HasColumnType("bigint");
        builder.Property(x => x.PeriodParticipationUnknown).HasColumnName("period_participation_unknown").HasColumnType("bigint");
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
        builder.Property(x => x.PtsAvailableRows).HasColumnName("pts_available_rows").HasColumnType("bigint");
        builder.Property(x => x.PtsObservedAppearances).HasColumnName("pts_observed_appearances").HasColumnType("bigint");
        builder.Property(x => x.PtsPerGameAppearanceWithPeriod).HasColumnName("pts_per_game_appearance_with_period").HasColumnType("numeric");
        builder.Property(x => x.PtsPerAvailableBoxscore).HasColumnName("pts_per_available_boxscore").HasColumnType("numeric");
        builder.Property(x => x.PtsPerObservedPeriodAppearance).HasColumnName("pts_per_observed_period_appearance").HasColumnType("numeric");
        builder.Property(x => x.FgPct).HasColumnName("fg_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg3Pct).HasColumnName("fg3_pct").HasColumnType("numeric");
        builder.Property(x => x.FtPct).HasColumnName("ft_pct").HasColumnType("numeric");
        builder.Property(x => x.Fg2m).HasColumnName("fg2m").HasColumnType("bigint");
        builder.Property(x => x.Fg2a).HasColumnName("fg2a").HasColumnType("bigint");
        builder.Property(x => x.Fg2Pct).HasColumnName("fg2_pct").HasColumnType("numeric");
        builder.Property(x => x.EfgPct).HasColumnName("efg_pct").HasColumnType("numeric");
    }
}

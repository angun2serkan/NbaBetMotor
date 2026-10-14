using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Infrastructure.DataAccess.Views;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class BoxscoreValidationViewConfiguration : IEntityTypeConfiguration<BoxscoreValidationView>
{
    public void Configure(EntityTypeBuilder<BoxscoreValidationView> builder)
    {
        builder.HasNoKey();
        builder.ToView("v_boxscore_validation", "nba");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property(x => x.IssueCode).HasColumnName("issue_code").HasColumnType("text");
        builder.Property(x => x.ExpectedValue).HasColumnName("expected_value").HasColumnType("numeric");
        builder.Property(x => x.ObservedValue).HasColumnName("observed_value").HasColumnType("numeric");
        builder.Property(x => x.Details).HasColumnName("details").HasColumnType("text");
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class GameTeamConfiguration : IEntityTypeConfiguration<GameTeam>
{
    public void Configure(EntityTypeBuilder<GameTeam> builder)
    {
        builder.ToTable("game_teams", "nba", table =>
        {
            table.HasCheckConstraint("game_teams_side_check", "(side = ANY (ARRAY['home'::text, 'away'::text]))");
        });
        builder.HasKey(x => new { x.GameId, x.TeamSeasonId }).HasName("game_teams_pkey");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.Side).HasColumnName("side").HasColumnType("text").IsRequired();
        builder.Property(x => x.ReportedScore).HasColumnName("reported_score").HasColumnType("nba.stat_count");
        builder.Property(x => x.ScheduleSnapshotId).HasColumnName("schedule_snapshot_id").HasColumnType("bigint");
        builder.HasOne<Game>().WithMany().HasForeignKey(x => new { x.GameId, x.SeasonId }).HasPrincipalKey(x => new { x.GameId, x.SeasonId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("game_teams_game_id_season_id_fkey");
        builder.HasIndex(x => new { x.GameId, x.Side }).IsUnique().HasDatabaseName("game_teams_game_id_side_key");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.ScheduleSnapshotId).HasPrincipalKey(x => x.SnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("game_teams_schedule_snapshot_fk");
        builder.HasOne<TeamSeason>().WithMany().HasForeignKey(x => new { x.SeasonId, x.TeamSeasonId }).HasPrincipalKey(x => new { x.SeasonId, x.TeamSeasonId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("game_teams_season_id_team_season_id_fkey");
        builder.HasIndex(x => new { x.TeamSeasonId, x.GameId }).HasDatabaseName("game_teams_season_team_idx");
    }
}

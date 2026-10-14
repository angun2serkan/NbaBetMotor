using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class BoxScoreCoverageConfiguration : IEntityTypeConfiguration<BoxScoreCoverage>
{
    public void Configure(EntityTypeBuilder<BoxScoreCoverage> builder)
    {
        builder.ToTable("box_score_coverage", "nba", table =>
        {
            table.HasCheckConstraint("box_score_coverage_check", "((dataset <> 'line_score'::text) OR (scope_no > 0))");
            table.HasCheckConstraint("box_score_coverage_check1", "((state <> 'available'::text) OR (source_snapshot_id IS NOT NULL))");
            table.HasCheckConstraint("box_score_coverage_dataset_check", "(dataset = ANY (ARRAY['team_basic'::text, 'player_basic'::text, 'team_advanced'::text, 'player_advanced'::text, 'line_score'::text]))");
            table.HasCheckConstraint("box_score_coverage_state_check", "(state = ANY (ARRAY['pending'::text, 'available'::text, 'unavailable'::text, 'failed'::text]))");
        });
        builder.HasKey(x => new { x.GameId, x.TeamSeasonId, x.ScopeNo, x.Dataset }).HasName("box_score_coverage_pkey");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property(x => x.Dataset).HasColumnName("dataset").HasColumnType("text").IsRequired();
        builder.Property(x => x.State).HasColumnName("state").HasColumnType("text").IsRequired().HasDefaultValueSql("'pending'::text");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.CheckedAt).HasColumnName("checked_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.ErrorText).HasColumnName("error_text").HasColumnType("text");
        builder.HasOne<GameScope>().WithMany().HasForeignKey(x => new { x.GameId, x.ScopeNo }).HasPrincipalKey(x => new { x.GameId, x.ScopeNo }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("box_score_coverage_game_id_scope_no_fkey");
        builder.HasOne<GameTeam>().WithMany().HasForeignKey(x => new { x.GameId, x.TeamSeasonId }).HasPrincipalKey(x => new { x.GameId, x.TeamSeasonId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("box_score_coverage_game_id_team_season_id_fkey");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.SourceSnapshotId).HasPrincipalKey(x => x.SnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("box_score_coverage_source_snapshot_id_fkey");
        builder.HasIndex(x => new { x.State, x.GameId }).HasDatabaseName("coverage_pending_idx").HasFilter("(state = ANY (ARRAY['pending'::text, 'failed'::text]))");
    }
}

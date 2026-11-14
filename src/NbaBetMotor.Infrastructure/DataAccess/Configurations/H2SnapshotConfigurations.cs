using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities.Models;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

public sealed class H2SnapshotRunConfiguration : IEntityTypeConfiguration<H2SnapshotRun>
{
    public void Configure(EntityTypeBuilder<H2SnapshotRun> b)
    {
        b.Property(x => x.Id).HasColumnName("id");
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key");
        b.Property(x => x.Scope).HasColumnName("scope");
        b.Property(x => x.GameId).HasColumnName("game_id");
        b.Property(x => x.Title).HasColumnName("title");
        b.Property(x => x.Status).HasColumnName("status");
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.Property(x => x.CompletedAt).HasColumnName("completed_at");
        b.Property(x => x.TotalGames).HasColumnName("total_games");
        b.Property(x => x.ProcessedGames).HasColumnName("processed_games");
        b.Property(x => x.Error).HasColumnName("error");
        b.Property(x => x.ReportJson).HasColumnName("report_json");
        b.ToTable("h2_snapshot_runs", "ml", t =>
        {
            t.HasCheckConstraint("h2_snapshot_scope", "(scope='single_game' AND game_id IS NOT NULL) OR (scope='four_seasons' AND game_id IS NULL)");
            t.HasCheckConstraint("h2_snapshot_status", "status IN ('queued','running','completed','cancelled','failed')");
        });
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasIndex(x => x.IdempotencyKey).IsUnique();
        b.HasIndex(x => new { x.Status, x.CreatedAt });
    }
}

public sealed class H2SnapshotGameConfiguration : IEntityTypeConfiguration<H2SnapshotGame>
{
    public void Configure(EntityTypeBuilder<H2SnapshotGame> b)
    {
        b.Property(x => x.RunId).HasColumnName("run_id");
        b.Property(x => x.GameId).HasColumnName("game_id");
        b.Property(x => x.SeasonEndYear).HasColumnName("season_end_year");
        b.Property(x => x.GameDate).HasColumnName("game_date");
        b.Property(x => x.HomeTeam).HasColumnName("home_team");
        b.Property(x => x.AwayTeam).HasColumnName("away_team");
        b.Property(x => x.ExclusionReason).HasColumnName("exclusion_reason");
        b.Property(x => x.PlayerCount).HasColumnName("player_count");
        b.Property(x => x.ZeroH1Count).HasColumnName("zero_h1_count");
        b.Property(x => x.ValidTargetCount).HasColumnName("valid_target_count");
        b.Property(x => x.InputHash).HasColumnName("input_hash");
        b.Property(x => x.TargetHash).HasColumnName("target_hash");
        b.Property(x => x.CoverageJson).HasColumnName("coverage_json");
        b.ToTable("h2_snapshot_games", "ml");
        b.HasKey(x => new { x.RunId, x.GameId });
        b.HasIndex(x => new { x.RunId, x.SeasonEndYear, x.GameDate, x.GameId });
        b.HasOne<H2SnapshotRun>().WithMany().HasForeignKey(x => x.RunId);
        b.HasOne<H2SnapshotInput>().WithMany().HasForeignKey(x => x.InputHash);
        b.HasOne<H2SnapshotTarget>().WithMany().HasForeignKey(x => x.TargetHash);
    }
}

public sealed class H2SnapshotInputConfiguration : IEntityTypeConfiguration<H2SnapshotInput>
{
    public void Configure(EntityTypeBuilder<H2SnapshotInput> b)
    {
        b.Property(x => x.Hash).HasColumnName("hash");
        b.Property(x => x.Payload).HasColumnName("payload");
        b.ToTable("h2_snapshot_inputs", "ml");
        b.HasKey(x => x.Hash);
    }
}

public sealed class H2SnapshotTargetConfiguration : IEntityTypeConfiguration<H2SnapshotTarget>
{
    public void Configure(EntityTypeBuilder<H2SnapshotTarget> b)
    {
        b.Property(x => x.Hash).HasColumnName("hash");
        b.Property(x => x.Payload).HasColumnName("payload");
        b.ToTable("h2_snapshot_targets", "ml");
        b.HasKey(x => x.Hash);
    }
}

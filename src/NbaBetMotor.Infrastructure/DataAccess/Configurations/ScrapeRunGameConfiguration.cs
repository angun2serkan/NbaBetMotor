using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class ScrapeRunGameConfiguration : IEntityTypeConfiguration<ScrapeRunGame>
{
    public void Configure(EntityTypeBuilder<ScrapeRunGame> builder)
    {
        builder.ToTable("scrape_run_games", "nba", table =>
        {
            table.HasCheckConstraint("scrape_run_games_attempts_check", "(attempts >= 0)");
            table.HasCheckConstraint("scrape_run_games_check", "((away_score >= 0) AND (home_score >= 0))");
            table.HasCheckConstraint("scrape_run_games_check1", "(finished_at >= started_at)");
            table.HasCheckConstraint("scrape_run_games_status_check", "(status = ANY (ARRAY['pending'::text, 'processing'::text, 'succeeded'::text, 'already_saved'::text, 'failed'::text, 'interrupted'::text, 'not_ready'::text, 'excluded'::text, 'needs_review'::text]))");
        });
        builder.HasKey(x => new { x.RunId, x.GameKey }).HasName("scrape_run_games_pkey");
        builder.Property(x => x.RunId).HasColumnName("run_id").HasColumnType("bigint");
        builder.Property(x => x.GameKey).HasColumnName("game_key").HasColumnType("text").IsRequired();
        builder.Property(x => x.BrefGameId).HasColumnName("bref_game_id").HasColumnType("text");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.GameDate).HasColumnName("game_date").HasColumnType("date");
        builder.Property(x => x.AwayTeam).HasColumnName("away_team").HasColumnType("text").IsRequired();
        builder.Property(x => x.HomeTeam).HasColumnName("home_team").HasColumnType("text").IsRequired();
        builder.Property(x => x.AwayBrefCode).HasColumnName("away_bref_code").HasColumnType("text").IsRequired();
        builder.Property(x => x.HomeBrefCode).HasColumnName("home_bref_code").HasColumnType("text").IsRequired();
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasColumnType("text");
        builder.Property(x => x.AwayScore).HasColumnName("away_score").HasColumnType("integer");
        builder.Property(x => x.HomeScore).HasColumnName("home_score").HasColumnType("integer");
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired().HasDefaultValueSql("'pending'::text");
        builder.Property(x => x.Attempts).HasColumnName("attempts").HasColumnType("integer").HasDefaultValueSql("0");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ErrorText).HasColumnName("error_text").HasColumnType("text");
        builder.Property(x => x.StartedAt).HasColumnName("started_at").HasColumnType("timestamp with time zone");
        builder.Property(x => x.FinishedAt).HasColumnName("finished_at").HasColumnType("timestamp with time zone");
        builder.HasOne<Game>().WithMany().HasForeignKey(x => x.GameId).HasPrincipalKey(x => x.GameId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_games_game_id_fkey");
        builder.HasOne<ScrapeRun>().WithMany().HasForeignKey(x => x.RunId).HasPrincipalKey(x => x.RunId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_games_run_id_fkey");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => x.SourceSnapshotId).HasPrincipalKey(x => x.SnapshotId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("scrape_run_games_source_snapshot_id_fkey");
        builder.HasIndex(x => new { x.RunId, x.Status, x.GameDate, x.GameKey }).HasDatabaseName("scrape_run_games_status_idx");
    }
}

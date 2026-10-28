using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class CardGenerationRunRecordConfiguration : IEntityTypeConfiguration<CardGenerationRunRecord>
{
    public void Configure(EntityTypeBuilder<CardGenerationRunRecord> builder)
    {
        builder.ToTable("card_generation_runs", "ml", table =>
        {
            table.HasCheckConstraint("card_generation_runs_kind_check", "kind IN ('annual','daily','historical_daily_backfill')");
            table.HasCheckConstraint("card_generation_runs_kind_cutoff_check", "(kind = 'annual' AND as_of_date_exclusive IS NULL) OR (kind IN ('daily','historical_daily_backfill') AND as_of_date_exclusive IS NOT NULL)");
            table.HasCheckConstraint("card_generation_runs_scope_check", "publication_scope IN ('full','subset')");
            table.HasCheckConstraint("card_generation_runs_status_check", "status IN ('queued','capturing','running','succeeded','partial','failed','cancelled','interrupted')");
            table.HasCheckConstraint("card_generation_runs_readiness_check", "readiness_status IN ('unknown','waiting_source','ready','blocked_quality')");
            table.HasCheckConstraint("card_generation_runs_kind_nonempty_check", "btrim(kind) <> ''");
            table.HasCheckConstraint("card_generation_runs_year_check", "season_end_year BETWEEN 2 AND 9998");
            table.HasCheckConstraint("card_generation_runs_publication_scope_nonempty_check", "btrim(publication_scope) <> ''");
            table.HasCheckConstraint("card_generation_runs_expected_player_ids_check", "expected_player_ids IS NULL OR (array_ndims(expected_player_ids) = 1 AND array_position(expected_player_ids, NULL) IS NULL AND 0 < ALL(expected_player_ids))");
            table.HasCheckConstraint("card_generation_runs_idempotency_key_nonempty_check", "btrim(idempotency_key) <> ''");
            table.HasCheckConstraint("card_generation_runs_logical_job_key_nonempty_check", "btrim(logical_job_key) <> ''");
            table.HasCheckConstraint("card_generation_runs_status_nonempty_check", "btrim(status) <> ''");
            table.HasCheckConstraint("card_generation_runs_readiness_status_nonempty_check", "btrim(readiness_status) <> ''");
            table.HasCheckConstraint("card_generation_runs_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
        });
        builder.HasKey(x => x.RunId).HasName("card_generation_runs_pkey");
        builder.Property(x => x.RunId).HasColumnName("run_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.Kind).HasColumnName("kind").HasColumnType("text").IsRequired().HasDefaultValue("annual");
        builder.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        builder.Property(x => x.AsOfDateExclusive).HasColumnName("as_of_date_exclusive").HasColumnType("date");
        builder.Property(x => x.ProfileId).HasColumnName("profile_id").HasColumnType("bigint");
        builder.Property(x => x.SnapshotId).HasColumnName("snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ReferencePublicationId).HasColumnName("reference_publication_id").HasColumnType("bigint");
        builder.Property(x => x.PublicationScope).HasColumnName("publication_scope").HasColumnType("text").IsRequired().HasDefaultValue("full");
        builder.Property(x => x.ExpectedPlayerIds).HasColumnName("expected_player_ids").HasColumnType("bigint[]").IsRequired().HasDefaultValueSql("ARRAY[]::bigint[]");
        builder.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").HasColumnType("text").IsRequired();
        builder.Property(x => x.LogicalJobKey).HasColumnName("logical_job_key").HasColumnType("text").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired().HasDefaultValue("queued");
        builder.Property(x => x.ReadinessStatus).HasColumnName("readiness_status").HasColumnType("text").IsRequired().HasDefaultValue("unknown");
        builder.Property(x => x.ParentRunId).HasColumnName("parent_run_id").HasColumnType("bigint");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_generation_runs_season_fkey");
        builder.HasOne<CardProfileRecord>().WithMany().HasForeignKey(x => x.ProfileId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_generation_runs_profile_fkey");
        builder.HasOne<CardInputSnapshotRecord>().WithMany().HasForeignKey(x => x.SnapshotId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_generation_runs_snapshot_fkey");
        builder.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.ReferencePublicationId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_generation_runs_reference_publication_fkey");
        builder.HasOne<CardGenerationRunRecord>().WithMany().HasForeignKey(x => x.ParentRunId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_generation_runs_parent_run_fkey");
        builder.HasIndex(x => x.IdempotencyKey).IsUnique()
            .HasDatabaseName("card_generation_runs_idempotency_key");
        builder.HasIndex(x => x.LogicalJobKey).IsUnique().HasFilter("status IN ('queued','capturing','running')")
            .HasDatabaseName("card_generation_runs_active_job_key");
        builder.HasIndex(x => new { x.Status, x.RunId })
            .HasDatabaseName("card_generation_runs_status_idx");
        builder.HasIndex(x => x.SnapshotId)
            .HasDatabaseName("card_generation_runs_snapshot_idx");
    }
}

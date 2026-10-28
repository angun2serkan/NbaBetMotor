using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class CardPublicationRecordConfiguration : IEntityTypeConfiguration<CardPublicationRecord>
{
    public void Configure(EntityTypeBuilder<CardPublicationRecord> builder)
    {
        builder.ToTable("card_publications", "ml", table =>
        {
            table.HasCheckConstraint("card_publications_kind_check", "kind IN ('annual','daily')");
            table.HasCheckConstraint("card_publications_kind_cutoff_check", "(kind = 'annual' AND as_of_date_exclusive IS NULL) OR (kind = 'daily' AND as_of_date_exclusive IS NOT NULL)");
            table.HasCheckConstraint("card_publications_scope_check", "publication_scope IN ('full','subset')");
            table.HasCheckConstraint("card_publications_status_check", "status IN ('draft','published')");
            table.HasCheckConstraint("card_publications_published_at_check", "(status = 'draft' AND published_at IS NULL) OR (status = 'published' AND published_at IS NOT NULL)");
            table.HasCheckConstraint("card_publications_kind_nonempty_check", "btrim(kind) <> ''");
            table.HasCheckConstraint("card_publications_year_check", "season_end_year BETWEEN 2 AND 9998");
            table.HasCheckConstraint("card_publications_publication_scope_nonempty_check", "btrim(publication_scope) <> ''");
            table.HasCheckConstraint("card_publications_expected_player_ids_check", "expected_player_ids IS NULL OR (array_ndims(expected_player_ids) = 1 AND array_position(expected_player_ids, NULL) IS NULL AND 0 < ALL(expected_player_ids))");
            table.HasCheckConstraint("card_publications_manifest_hash_check", "manifest_hash ~ '^[a-f0-9]{64}$'");
            table.HasCheckConstraint("card_publications_status_nonempty_check", "btrim(status) <> ''");
            table.HasCheckConstraint("card_publications_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
        });
        builder.HasKey(x => x.PublicationId).HasName("card_publications_pkey");
        builder.Property(x => x.PublicationId).HasColumnName("publication_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.Kind).HasColumnName("kind").HasColumnType("text").IsRequired().HasDefaultValue("annual");
        builder.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        builder.Property(x => x.AsOfDateExclusive).HasColumnName("as_of_date_exclusive").HasColumnType("date");
        builder.Property(x => x.ProfileId).HasColumnName("profile_id").HasColumnType("bigint");
        builder.Property(x => x.SnapshotId).HasColumnName("snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ReferencePublicationId).HasColumnName("reference_publication_id").HasColumnType("bigint");
        builder.Property(x => x.PublicationScope).HasColumnName("publication_scope").HasColumnType("text").IsRequired().HasDefaultValue("full");
        builder.Property(x => x.ExpectedPlayerIds).HasColumnName("expected_player_ids").HasColumnType("bigint[]").IsRequired().HasDefaultValueSql("ARRAY[]::bigint[]");
        builder.Property(x => x.ManifestHash).HasColumnName("manifest_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired().HasDefaultValue("draft");
        builder.Property(x => x.PublishedAt).HasColumnName("published_at").HasColumnType("timestamp with time zone");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publications_season_fkey");
        builder.HasOne<CardProfileRecord>().WithMany().HasForeignKey(x => x.ProfileId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publications_profile_fkey");
        builder.HasOne<CardInputSnapshotRecord>().WithMany().HasForeignKey(x => x.SnapshotId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publications_snapshot_fkey");
        builder.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.ReferencePublicationId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publications_reference_publication_fkey");
        builder.HasIndex(x => x.ManifestHash).IsUnique()
            .HasDatabaseName("card_publications_manifest_key");
        builder.HasIndex(x => new { x.Kind, x.SeasonEndYear, x.AsOfDateExclusive, x.ProfileId, x.PublicationScope })
            .HasDatabaseName("card_publications_family_idx");
        builder.HasIndex(x => x.SnapshotId)
            .HasDatabaseName("card_publications_snapshot_idx");
    }
}

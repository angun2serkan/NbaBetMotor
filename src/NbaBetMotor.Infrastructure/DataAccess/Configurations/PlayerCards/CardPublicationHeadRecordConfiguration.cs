using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class CardPublicationHeadRecordConfiguration : IEntityTypeConfiguration<CardPublicationHeadRecord>
{
    public void Configure(EntityTypeBuilder<CardPublicationHeadRecord> builder)
    {
        builder.ToTable("card_publication_heads", "ml", table =>
        {
            table.HasCheckConstraint("card_publication_heads_kind_check", "kind IN ('annual','daily')");
            table.HasCheckConstraint("card_publication_heads_kind_cutoff_check", "(kind = 'annual' AND as_of_date_exclusive IS NULL) OR (kind = 'daily' AND as_of_date_exclusive IS NOT NULL)");
            table.HasCheckConstraint("card_publication_heads_scope_check", "publication_scope IN ('full','subset')");
            table.HasCheckConstraint("card_publication_heads_revision_check", "revision > 0");
            table.HasCheckConstraint("card_publication_heads_current_kind_check", "NOT is_current OR kind = 'daily'");
            table.HasCheckConstraint("card_publication_heads_head_key_nonempty_check", "btrim(head_key) <> ''");
            table.HasCheckConstraint("card_publication_heads_kind_nonempty_check", "btrim(kind) <> ''");
            table.HasCheckConstraint("card_publication_heads_year_check", "season_end_year BETWEEN 2 AND 9998");
            table.HasCheckConstraint("card_publication_heads_publication_scope_nonempty_check", "btrim(publication_scope) <> ''");
            table.HasCheckConstraint("card_publication_heads_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
        });
        builder.HasKey(x => x.HeadKey).HasName("card_publication_heads_pkey");
        builder.Property(x => x.HeadKey).HasColumnName("head_key").HasColumnType("text").IsRequired();
        builder.Property(x => x.Kind).HasColumnName("kind").HasColumnType("text").IsRequired().HasDefaultValue("annual");
        builder.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        builder.Property(x => x.AsOfDateExclusive).HasColumnName("as_of_date_exclusive").HasColumnType("date");
        builder.Property(x => x.ProfileId).HasColumnName("profile_id").HasColumnType("bigint");
        builder.Property(x => x.PublicationScope).HasColumnName("publication_scope").HasColumnType("text").IsRequired().HasDefaultValue("full");
        builder.Property(x => x.IsCurrent).HasColumnName("is_current").HasColumnType("boolean").HasDefaultValue(false);
        builder.Property(x => x.PublicationId).HasColumnName("publication_id").HasColumnType("bigint");
        builder.Property(x => x.Revision).HasColumnName("revision").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publication_heads_season_fkey");
        builder.HasOne<CardProfileRecord>().WithMany().HasForeignKey(x => x.ProfileId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publication_heads_profile_fkey");
        builder.HasOne<CardPublicationRecord>().WithMany().HasForeignKey(x => x.PublicationId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_publication_heads_publication_fkey");
        builder.HasIndex(x => new { x.Kind, x.SeasonEndYear, x.ProfileId, x.PublicationScope }, "AnnualFamily").IsUnique().HasFilter("kind = 'annual'")
            .HasDatabaseName("card_publication_heads_annual_family_key");
        builder.HasIndex(x => new { x.Kind, x.SeasonEndYear, x.ProfileId, x.PublicationScope }, "DailyCurrent").IsUnique().HasFilter("kind = 'daily' AND is_current")
            .HasDatabaseName("card_publication_heads_daily_current_key");
        builder.HasIndex(x => new { x.Kind, x.SeasonEndYear, x.AsOfDateExclusive, x.ProfileId, x.PublicationScope }).IsUnique().HasFilter("kind = 'daily' AND NOT is_current")
            .HasDatabaseName("card_publication_heads_daily_date_key");
        builder.HasIndex(x => x.PublicationId)
            .HasDatabaseName("card_publication_heads_publication_idx");
    }
}

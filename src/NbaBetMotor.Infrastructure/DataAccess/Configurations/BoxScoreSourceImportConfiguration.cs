using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class BoxScoreSourceImportConfiguration : IEntityTypeConfiguration<BoxScoreSourceImport>
{
    public void Configure(EntityTypeBuilder<BoxScoreSourceImport> builder)
    {
        builder.ToTable("box_score_source_imports", "nba", t =>
        {
            t.HasCheckConstraint("box_score_source_imports_provider_check", "provider = 'nba'");
            t.HasCheckConstraint("box_score_source_imports_external_id_check", "external_game_id ~ '^002[0-9]{7}$'");
            t.HasCheckConstraint("box_score_source_imports_hash_check", "content_hash ~ '^[a-f0-9]{64}$'");
            t.HasCheckConstraint("box_score_source_imports_status_check", "status IN ('pending_identity','conflict','published','matched')");
            t.HasCheckConstraint("box_score_source_imports_version_check", "version > 0");
            t.HasCheckConstraint("box_score_source_imports_published_game_check", "status NOT IN ('published','matched') OR game_id IS NOT NULL");
        });
        builder.HasKey(x => x.ImportId).HasName("box_score_source_imports_pkey");
        builder.Property(x => x.ImportId).HasColumnName("source_import_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.Provider).HasColumnName("provider").HasColumnType("text").IsRequired();
        builder.Property(x => x.ExternalGameId).HasColumnName("external_game_id").HasColumnType("text").IsRequired();
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.SourceSnapshotId).HasColumnName("source_snapshot_id").HasColumnType("bigint");
        builder.Property(x => x.ParsedNbaGameJson).HasColumnName("parsed_nba_game_json").HasColumnType("jsonb").IsRequired();
        builder.Property(x => x.ContentHash).HasColumnName("content_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").HasDefaultValue("pending_identity").IsRequired();
        builder.Property(x => x.Version).HasColumnName("version").HasColumnType("integer").HasDefaultValue(1).IsConcurrencyToken();
        builder.Property(x => x.Reason).HasColumnName("reason").HasColumnType("text");
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.Property(x => x.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.Property(x => x.PublishedAt).HasColumnName("published_at").HasColumnType("timestamp with time zone");
        builder.HasOne<SourceSnapshot>().WithMany().HasForeignKey(x => new { x.SourceSnapshotId, x.Provider })
            .HasPrincipalKey(x => new { x.SnapshotId, x.Provider }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("box_score_source_imports_snapshot_provider_fkey");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("box_score_source_imports_season_fkey");
        builder.HasOne<Game>().WithMany().HasForeignKey(x => new { x.GameId, x.SeasonId })
            .HasPrincipalKey(x => new { x.GameId, x.SeasonId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("box_score_source_imports_game_season_fkey");
        builder.HasIndex(x => new { x.Provider, x.SourceSnapshotId }).IsUnique().HasDatabaseName("box_score_source_imports_snapshot_key");
        builder.HasIndex(x => new { x.Provider, x.ExternalGameId, x.ImportId }).HasDatabaseName("box_score_source_imports_source_idx");
        builder.HasIndex(x => new { x.GameId, x.ImportId }).HasDatabaseName("box_score_source_imports_game_idx");
        builder.HasIndex(x => new { x.Status, x.ImportId }).HasDatabaseName("box_score_source_imports_status_idx");
    }
}

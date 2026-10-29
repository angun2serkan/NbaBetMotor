using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class CardInputSnapshotRecordConfiguration : IEntityTypeConfiguration<CardInputSnapshotRecord>
{
    public void Configure(EntityTypeBuilder<CardInputSnapshotRecord> builder)
    {
        builder.ToTable("card_input_snapshots", "ml", table =>
        {
            table.HasCheckConstraint("card_input_snapshots_kind_check", "kind IN ('annual','daily')");
            table.HasCheckConstraint("card_input_snapshots_kind_cutoff_check", "(kind = 'annual' AND as_of_date_exclusive IS NULL) OR (kind = 'daily' AND as_of_date_exclusive IS NOT NULL)");
            table.HasCheckConstraint("card_input_snapshots_coverage_check", "source_coverage IN ('unknown','partial','complete')");
            table.HasCheckConstraint("card_input_snapshots_quality_check", "quality_status IN ('unknown','accepted','blocked')");
            table.HasCheckConstraint("card_input_snapshots_review_policy_check", "review_policy IN ('block', 'exclude_pending_reviews_v1')");
            table.HasCheckConstraint("card_input_snapshots_excluded_games_json_check", "jsonb_typeof(excluded_games_json) = 'array' AND NOT jsonb_path_exists(excluded_games_json, '$[*] ? (@.type() != \"object\")') AND (review_policy <> 'block' OR excluded_games_json = '[]'::jsonb)");
            table.HasCheckConstraint("card_input_snapshots_status_check", "status IN ('capturing','ready')");
            table.HasCheckConstraint("card_input_snapshots_kind_nonempty_check", "btrim(kind) <> ''");
            table.HasCheckConstraint("card_input_snapshots_year_check", "season_end_year BETWEEN 2 AND 9998");
            table.HasCheckConstraint("card_input_snapshots_input_hash_check", "input_hash ~ '^[a-f0-9]{64}$'");
            table.HasCheckConstraint("card_input_snapshots_player_ids_check", "player_ids IS NULL OR (array_ndims(player_ids) = 1 AND array_position(player_ids, NULL) IS NULL AND 0 < ALL(player_ids))");
            table.HasCheckConstraint("card_input_snapshots_expected_player_ids_check", "expected_player_ids IS NULL OR (array_ndims(expected_player_ids) = 1 AND array_position(expected_player_ids, NULL) IS NULL AND 0 < ALL(expected_player_ids))");
            table.HasCheckConstraint("card_input_snapshots_player_universe_version_nonempty_check", "player_universe_version IS NULL OR btrim(player_universe_version) <> ''");
            table.HasCheckConstraint("card_input_snapshots_game_ids_check", "game_ids IS NULL OR (array_ndims(game_ids) = 1 AND array_position(game_ids, NULL) IS NULL AND 0 < ALL(game_ids))");
            table.HasCheckConstraint("card_input_snapshots_expected_game_ids_check", "expected_game_ids IS NULL OR (array_ndims(expected_game_ids) = 1 AND array_position(expected_game_ids, NULL) IS NULL AND 0 < ALL(expected_game_ids))");
            table.HasCheckConstraint("card_input_snapshots_source_coverage_nonempty_check", "btrim(source_coverage) <> ''");
            table.HasCheckConstraint("card_input_snapshots_quality_status_nonempty_check", "btrim(quality_status) <> ''");
            table.HasCheckConstraint("card_input_snapshots_evidence_json_check", "jsonb_typeof(evidence_json) = 'object'");
            table.HasCheckConstraint("card_input_snapshots_status_nonempty_check", "btrim(status) <> ''");
            table.HasCheckConstraint("card_input_snapshots_cutoff_range_check", "as_of_date_exclusive IS NULL OR (as_of_date_exclusive >= make_date(season_end_year - 1, 10, 1) AND as_of_date_exclusive <= make_date(season_end_year, 10, 1))");
        });
        builder.HasKey(x => x.SnapshotId).HasName("card_input_snapshots_pkey");
        builder.Property(x => x.SnapshotId).HasColumnName("snapshot_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.Kind).HasColumnName("kind").HasColumnType("text").IsRequired().HasDefaultValue("annual");
        builder.Property(x => x.SeasonEndYear).HasColumnName("season_end_year").HasColumnType("smallint");
        builder.Property(x => x.AsOfDateExclusive).HasColumnName("as_of_date_exclusive").HasColumnType("date");
        builder.Property(x => x.InputHash).HasColumnName("input_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.PlayerIds).HasColumnName("player_ids").HasColumnType("bigint[]").IsRequired().HasDefaultValueSql("ARRAY[]::bigint[]");
        builder.Property(x => x.ExpectedPlayerIds).HasColumnName("expected_player_ids").HasColumnType("bigint[]");
        builder.Property(x => x.PlayerUniverseVersion).HasColumnName("player_universe_version").HasColumnType("text");
        builder.Property(x => x.GameIds).HasColumnName("game_ids").HasColumnType("bigint[]").IsRequired().HasDefaultValueSql("ARRAY[]::bigint[]");
        builder.Property(x => x.ExpectedGameIds).HasColumnName("expected_game_ids").HasColumnType("bigint[]");
        builder.Property(x => x.SourceCapturedAt).HasColumnName("source_captured_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.Property(x => x.SourceCoverage).HasColumnName("source_coverage").HasColumnType("text").IsRequired().HasDefaultValue("unknown");
        builder.Property(x => x.QualityStatus).HasColumnName("quality_status").HasColumnType("text").IsRequired().HasDefaultValue("unknown");
        builder.Property(x => x.ReviewPolicy).HasColumnName("review_policy").HasColumnType("text").IsRequired().HasDefaultValue("block");
        builder.Property(x => x.ExcludedGamesJson).HasColumnName("excluded_games_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("[]");
        builder.Property(x => x.IsSeasonClosed).HasColumnName("is_season_closed").HasColumnType("boolean").HasDefaultValue(false);
        builder.Property(x => x.EvidenceJson).HasColumnName("evidence_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("{}");
        builder.Property(x => x.Status).HasColumnName("status").HasColumnType("text").IsRequired().HasDefaultValue("capturing");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonEndYear).HasPrincipalKey(x => x.EndYear)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("card_input_snapshots_season_fkey");
        builder.HasIndex(x => x.InputHash).IsUnique()
            .HasDatabaseName("card_input_snapshots_hash_key");
        builder.HasIndex(x => new { x.Kind, x.SeasonEndYear, x.AsOfDateExclusive })
            .HasDatabaseName("card_input_snapshots_season_cutoff_idx");
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class SourceSnapshotConfiguration : IEntityTypeConfiguration<SourceSnapshot>
{
    public void Configure(EntityTypeBuilder<SourceSnapshot> builder)
    {
        builder.ToTable("source_snapshots", "nba", table =>
        {
            table.HasCheckConstraint("source_snapshots_body_sha256_check", "(body_sha256 ~ '^[a-f0-9]{64}$'::text)");
            table.HasCheckConstraint("source_snapshots_http_status_check", "((http_status >= 100) AND (http_status <= 599))");
        });
        builder.HasKey(x => x.SnapshotId).HasName("source_snapshots_pkey");
        builder.Property(x => x.SnapshotId).HasColumnName("snapshot_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.RunId).HasColumnName("run_id").HasColumnType("bigint");
        builder.Property(x => x.Url).HasColumnName("url").HasColumnType("text").IsRequired();
        builder.Property(x => x.FetchedAt).HasColumnName("fetched_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.Property(x => x.HttpStatus).HasColumnName("http_status").HasColumnType("smallint");
        builder.Property(x => x.BodySha256).HasColumnName("body_sha256").HasColumnType("text");
        builder.Property(x => x.RawHtmlPath).HasColumnName("raw_html_path").HasColumnType("text");
        builder.Property(x => x.ParserVersion).HasColumnName("parser_version").HasColumnType("text").IsRequired();
        builder.Property(x => x.ErrorText).HasColumnName("error_text").HasColumnType("text");
        builder.HasOne<ScrapeRun>().WithMany().HasForeignKey(x => x.RunId).HasPrincipalKey(x => x.RunId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("source_snapshots_run_id_fkey");
        builder.HasIndex(x => new { x.Url, x.FetchedAt }).HasDatabaseName("source_snapshots_url_time_idx").IsDescending(false, true);
    }
}

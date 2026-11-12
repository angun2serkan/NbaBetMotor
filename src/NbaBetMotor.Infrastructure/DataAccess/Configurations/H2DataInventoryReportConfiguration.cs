using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities.Models;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

public sealed class H2DataInventoryReportConfiguration : IEntityTypeConfiguration<H2DataInventoryReportRecord>
{
    public void Configure(EntityTypeBuilder<H2DataInventoryReportRecord> b)
    {
        b.ToTable("h2_data_inventory_reports", "ml", table =>
        {
            table.HasCheckConstraint("h2_data_inventory_reports_text_check", "length(btrim(title)) BETWEEN 1 AND 160 AND length(btrim(idempotency_key)) BETWEEN 1 AND 160");
            table.HasCheckConstraint("h2_data_inventory_reports_hash_check", "payload_hash ~ '^[a-f0-9]{64}$'");
        });
        b.HasKey(x => x.Id).HasName("h2_data_inventory_reports_pkey");
        b.Property(x => x.Id).HasColumnName("report_id").ValueGeneratedNever();
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").IsRequired();
        b.Property(x => x.Title).HasColumnName("title").IsRequired();
        b.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("text").IsRequired();
        b.Property(x => x.PayloadHash).HasColumnName("payload_hash").IsRequired();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName("h2_data_inventory_reports_key_uq");
        b.HasIndex(x => new { x.CreatedAt, x.Id }).HasDatabaseName("h2_data_inventory_reports_created_idx");
    }
}

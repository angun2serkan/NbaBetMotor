using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities.Models;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

public sealed class H2MinutesTestDefinitionConfiguration : IEntityTypeConfiguration<H2MinutesTestDefinitionRecord>
{
    public void Configure(EntityTypeBuilder<H2MinutesTestDefinitionRecord> b)
    {
        b.ToTable("h2_minutes_test_definitions", "ml", table =>
        {
            table.HasCheckConstraint("h2_minutes_test_definitions_model_check", "model IN ('ridge','random_forest','catboost','ebm')");
            table.HasCheckConstraint("h2_minutes_test_definitions_window_check", "card_window IN (0,5,10,20)");
            table.HasCheckConstraint("h2_minutes_test_definitions_text_check", "length(btrim(title)) BETWEEN 1 AND 160 AND length(btrim(purpose)) BETWEEN 1 AND 4000 AND length(btrim(idempotency_key)) BETWEEN 1 AND 160");
            table.HasCheckConstraint("h2_minutes_test_definitions_hash_check", "request_hash ~ '^[a-f0-9]{64}$'");
        });
        b.HasKey(x => x.Id).HasName("h2_minutes_test_definitions_pkey");
        b.Property(x => x.Id).HasColumnName("definition_id").ValueGeneratedNever();
        b.Property(x => x.IdempotencyKey).HasColumnName("idempotency_key").IsRequired();
        b.Property(x => x.RequestHash).HasColumnName("request_hash").IsRequired();
        b.Property(x => x.Title).HasColumnName("title").IsRequired();
        b.Property(x => x.Purpose).HasColumnName("purpose").IsRequired();
        b.Property(x => x.Model).HasColumnName("model").IsRequired();
        b.Property(x => x.CardWindow).HasColumnName("card_window");
        b.Property(x => x.ProtocolJson).HasColumnName("protocol_json").HasColumnType("text").IsRequired();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName("h2_minutes_test_definitions_key_uq");
        b.HasIndex(x => new { x.CreatedAt, x.Id }).HasDatabaseName("h2_minutes_test_definitions_created_idx");
    }
}

public sealed class H2MinutesReportConfiguration : IEntityTypeConfiguration<H2MinutesReportRecord>
{
    public void Configure(EntityTypeBuilder<H2MinutesReportRecord> b)
    {
        b.ToTable("h2_minutes_reports", "ml", table =>
        {
            table.HasCheckConstraint("h2_minutes_reports_title_check", "length(btrim(title)) BETWEEN 1 AND 160");
            table.HasCheckConstraint("h2_minutes_reports_status_check", "status IN ('completed','partial','failed')");
            table.HasCheckConstraint("h2_minutes_reports_hash_check", "payload_hash ~ '^[a-f0-9]{64}$'");
        });
        b.HasKey(x => x.Id).HasName("h2_minutes_reports_pkey");
        b.Property(x => x.Id).HasColumnName("report_id").ValueGeneratedNever();
        b.Property(x => x.TestDefinitionId).HasColumnName("definition_id");
        b.Property(x => x.Title).HasColumnName("title").IsRequired();
        b.Property(x => x.Status).HasColumnName("status").IsRequired();
        b.Property(x => x.PayloadJson).HasColumnName("payload_json").HasColumnType("text").IsRequired();
        b.Property(x => x.PayloadHash).HasColumnName("payload_hash").IsRequired();
        b.Property(x => x.CreatedAt).HasColumnName("created_at");
        b.HasOne<H2MinutesTestDefinitionRecord>().WithMany().HasForeignKey(x => x.TestDefinitionId)
            .OnDelete(DeleteBehavior.Restrict).HasConstraintName("h2_minutes_reports_definition_fkey");
        b.HasIndex(x => new { x.CreatedAt, x.Id }).HasDatabaseName("h2_minutes_reports_created_idx");
    }
}

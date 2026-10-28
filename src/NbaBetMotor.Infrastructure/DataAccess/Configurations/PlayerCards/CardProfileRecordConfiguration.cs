using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;
using NbaBetMotor.Domain.Entities.PlayerCards;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations.PlayerCards;

internal sealed class CardProfileRecordConfiguration : IEntityTypeConfiguration<CardProfileRecord>
{
    public void Configure(EntityTypeBuilder<CardProfileRecord> builder)
    {
        builder.ToTable("card_calculation_profiles", "ml", table =>
        {
            table.HasCheckConstraint("card_calculation_profiles_kind_check", "kind IN ('annual','daily')");
            table.HasCheckConstraint("card_calculation_profiles_kind_nonempty_check", "btrim(kind) <> ''");
            table.HasCheckConstraint("card_calculation_profiles_version_nonempty_check", "btrim(version) <> ''");
            table.HasCheckConstraint("card_calculation_profiles_calculator_version_nonempty_check", "btrim(calculator_version) <> ''");
            table.HasCheckConstraint("card_profiles_numeric_contract_version_nonempty_check", "btrim(numeric_contract_version) <> ''");
            table.HasCheckConstraint("card_calculation_profiles_parameters_json_check", "jsonb_typeof(parameters_json) = 'object'");
            table.HasCheckConstraint("card_calculation_profiles_profile_hash_check", "profile_hash ~ '^[a-f0-9]{64}$'");
        });
        builder.HasKey(x => x.ProfileId).HasName("card_calculation_profiles_pkey");
        builder.Property(x => x.ProfileId).HasColumnName("profile_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.Kind).HasColumnName("kind").HasColumnType("text").IsRequired().HasDefaultValue("annual");
        builder.Property(x => x.Version).HasColumnName("version").HasColumnType("text").IsRequired();
        builder.Property(x => x.CalculatorVersion).HasColumnName("calculator_version").HasColumnType("text").IsRequired();
        builder.Property(x => x.NumericContractVersion).HasColumnName("numeric_contract_version").HasColumnType("text").IsRequired();
        builder.Property(x => x.ParametersJson).HasColumnName("parameters_json").HasColumnType("jsonb").IsRequired().HasDefaultValue("{}");
        builder.Property(x => x.ProfileHash).HasColumnName("profile_hash").HasColumnType("text").IsRequired();
        builder.Property(x => x.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").HasDefaultValueSql("now()");
        builder.HasIndex(x => new { x.Kind, x.Version }).IsUnique()
            .HasDatabaseName("card_calculation_profiles_kind_version_key");
        builder.HasIndex(x => x.ProfileHash).IsUnique()
            .HasDatabaseName("card_calculation_profiles_hash_key");
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class PlayerExternalIdConfiguration : IEntityTypeConfiguration<PlayerExternalId>
{
    public void Configure(EntityTypeBuilder<PlayerExternalId> builder)
    {
        builder.ToTable("player_external_ids", "nba", t =>
        {
            t.HasCheckConstraint("player_external_ids_provider_check", "provider IN ('basketball_reference','nba','espn')");
            t.HasCheckConstraint("player_external_ids_external_id_check", "length(btrim(external_id)) > 0");
        });
        builder.HasKey(x => new { x.Provider, x.ExternalId }).HasName("player_external_ids_pkey");
        builder.Property(x => x.Provider).HasColumnName("provider").HasColumnType("text").IsRequired();
        builder.Property(x => x.ExternalId).HasColumnName("external_id").HasColumnType("text").IsRequired();
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("player_external_ids_player_id_fkey");
        builder.HasIndex(x => new { x.Provider, x.PlayerId }).IsUnique().HasDatabaseName("player_external_ids_canonical_key");
    }
}

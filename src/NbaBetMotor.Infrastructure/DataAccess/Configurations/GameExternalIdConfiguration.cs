using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class GameExternalIdConfiguration : IEntityTypeConfiguration<GameExternalId>
{
    public void Configure(EntityTypeBuilder<GameExternalId> builder)
    {
        builder.ToTable("game_external_ids", "nba", t =>
        {
            t.HasCheckConstraint("game_external_ids_provider_check", "provider IN ('basketball_reference','nba')");
            t.HasCheckConstraint("game_external_ids_external_id_check", "length(btrim(external_id)) > 0");
        });
        builder.HasKey(x => new { x.Provider, x.ExternalId }).HasName("game_external_ids_pkey");
        builder.Property(x => x.Provider).HasColumnName("provider").HasColumnType("text").IsRequired();
        builder.Property(x => x.ExternalId).HasColumnName("external_id").HasColumnType("text").IsRequired();
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.HasOne<Game>().WithMany().HasForeignKey(x => x.GameId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("game_external_ids_game_id_fkey");
        builder.HasIndex(x => new { x.Provider, x.GameId }).IsUnique().HasDatabaseName("game_external_ids_canonical_key");
    }
}

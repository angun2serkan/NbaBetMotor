using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class PlayerConfiguration : IEntityTypeConfiguration<Player>
{
    public void Configure(EntityTypeBuilder<Player> builder)
    {
        builder.ToTable("players", "nba", table =>
        {
            table.HasCheckConstraint("players_height_cm_check", "(height_cm > (0)::numeric)");
            table.HasCheckConstraint("players_listed_weight_kg_check", "(listed_weight_kg > (0)::numeric)");
            table.HasCheckConstraint("players_shoots_check", "(shoots = ANY (ARRAY['right'::text, 'left'::text, 'unknown'::text]))");
        });
        builder.HasKey(x => x.PlayerId).HasName("players_pkey");
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.BrefPlayerId).HasColumnName("bref_player_id").HasColumnType("text").IsRequired(false);
        builder.Property(x => x.FullName).HasColumnName("full_name").HasColumnType("text").IsRequired();
        builder.Property(x => x.BirthDate).HasColumnName("birth_date").HasColumnType("date");
        builder.Property(x => x.HeightCm).HasColumnName("height_cm").HasColumnType("numeric(6,2)");
        builder.Property(x => x.ListedWeightKg).HasColumnName("listed_weight_kg").HasColumnType("numeric(6,2)");
        builder.Property(x => x.Shoots).HasColumnName("shoots").HasColumnType("text");
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasColumnType("text");
        builder.HasIndex(x => x.BrefPlayerId).IsUnique().HasDatabaseName("players_bref_player_id_key");
    }
}

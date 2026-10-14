using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class FranchiseConfiguration : IEntityTypeConfiguration<Franchise>
{
    public void Configure(EntityTypeBuilder<Franchise> builder)
    {
        builder.ToTable("franchises", "nba");
        builder.HasKey(x => x.FranchiseId).HasName("franchises_pkey");
        builder.Property(x => x.FranchiseId).HasColumnName("franchise_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.Name).HasColumnName("name").HasColumnType("text").IsRequired();
    }
}

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class VenueConfiguration : IEntityTypeConfiguration<Venue>
{
    public void Configure(EntityTypeBuilder<Venue> builder)
    {
        builder.ToTable("venues", "nba");
        builder.HasKey(x => x.VenueId).HasName("venues_pkey");
        builder.Property(x => x.VenueId).HasColumnName("venue_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.Name).HasColumnName("name").HasColumnType("text").IsRequired();
        builder.Property(x => x.City).HasColumnName("city").HasColumnType("text");
        builder.Property(x => x.CountryCode).HasColumnName("country_code").HasColumnType("character(2)");
        builder.Property(x => x.TimezoneName).HasColumnName("timezone_name").HasColumnType("text");
    }
}

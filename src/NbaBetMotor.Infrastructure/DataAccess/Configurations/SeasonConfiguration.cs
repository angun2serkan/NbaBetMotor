using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class SeasonConfiguration : IEntityTypeConfiguration<Season>
{
    public void Configure(EntityTypeBuilder<Season> builder)
    {
        builder.ToTable("seasons", "nba", table =>
        {
            table.HasCheckConstraint("seasons_check", "(end_year = (start_year + 1))");
            table.HasCheckConstraint("seasons_check1", "(regular_season_end >= regular_season_start)");
        });
        builder.HasKey(x => x.SeasonId).HasName("seasons_pkey");
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.StartYear).HasColumnName("start_year").HasColumnType("smallint");
        builder.Property(x => x.EndYear).HasColumnName("end_year").HasColumnType("smallint");
        builder.Property(x => x.Label).HasColumnName("label").HasColumnType("text").IsRequired();
        builder.Property(x => x.RegularSeasonStart).HasColumnName("regular_season_start").HasColumnType("date");
        builder.Property(x => x.RegularSeasonEnd).HasColumnName("regular_season_end").HasColumnType("date");
        builder.HasAlternateKey(x => x.EndYear).HasName("seasons_end_year_key");
        builder.HasIndex(x => x.Label).IsUnique().HasDatabaseName("seasons_label_key");
    }
}

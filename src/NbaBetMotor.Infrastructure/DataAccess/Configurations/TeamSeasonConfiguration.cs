using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamSeasonConfiguration : IEntityTypeConfiguration<TeamSeason>
{
    public void Configure(EntityTypeBuilder<TeamSeason> builder)
    {
        builder.ToTable("team_seasons", "nba");
        builder.HasKey(x => x.TeamSeasonId).HasName("team_seasons_pkey");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint").UseIdentityAlwaysColumn();
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.FranchiseId).HasColumnName("franchise_id").HasColumnType("bigint");
        builder.Property(x => x.BrefCode).HasColumnName("bref_code").HasColumnType("text").IsRequired(false);
        builder.Property(x => x.Name).HasColumnName("name").HasColumnType("text").IsRequired();
        builder.Property(x => x.City).HasColumnName("city").HasColumnType("text");
        builder.Property(x => x.Conference).HasColumnName("conference").HasColumnType("text");
        builder.Property(x => x.Division).HasColumnName("division").HasColumnType("text");
        builder.Property(x => x.SourceUrl).HasColumnName("source_url").HasColumnType("text");
        builder.HasOne<Franchise>().WithMany().HasForeignKey(x => x.FranchiseId).HasPrincipalKey(x => x.FranchiseId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_seasons_franchise_id_fkey");
        builder.HasIndex(x => new { x.SeasonId, x.BrefCode }).IsUnique().HasDatabaseName("team_seasons_season_id_bref_code_key");
        builder.HasOne<Season>().WithMany().HasForeignKey(x => x.SeasonId).HasPrincipalKey(x => x.SeasonId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_seasons_season_id_fkey");
        builder.HasIndex(x => new { x.SeasonId, x.FranchiseId }).IsUnique().HasDatabaseName("team_seasons_season_id_franchise_id_key");
        builder.HasAlternateKey(x => new { x.SeasonId, x.TeamSeasonId }).HasName("team_seasons_season_id_team_season_id_key");
    }
}

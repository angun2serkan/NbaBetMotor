using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class TeamSeasonExternalIdConfiguration : IEntityTypeConfiguration<TeamSeasonExternalId>
{
    public void Configure(EntityTypeBuilder<TeamSeasonExternalId> builder)
    {
        builder.ToTable("team_season_external_ids", "nba", t =>
        {
            t.HasCheckConstraint("team_season_external_ids_provider_check", "provider IN ('basketball_reference','nba','espn')");
            t.HasCheckConstraint("team_season_external_ids_external_id_check", "length(btrim(external_id)) > 0");
        });
        builder.HasKey(x => new { x.Provider, x.SeasonId, x.ExternalId }).HasName("team_season_external_ids_pkey");
        builder.Property(x => x.Provider).HasColumnName("provider").HasColumnType("text").IsRequired();
        builder.Property(x => x.ExternalId).HasColumnName("external_id").HasColumnType("text").IsRequired();
        builder.Property(x => x.SeasonId).HasColumnName("season_id").HasColumnType("bigint");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.HasOne<TeamSeason>().WithMany().HasForeignKey(x => new { x.SeasonId, x.TeamSeasonId })
            .HasPrincipalKey(x => new { x.SeasonId, x.TeamSeasonId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("team_season_external_ids_season_team_fkey");
        builder.HasIndex(x => new { x.Provider, x.SeasonId, x.TeamSeasonId }).IsUnique().HasDatabaseName("team_season_external_ids_canonical_key");
    }
}

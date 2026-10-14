using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class GamePlayerConfiguration : IEntityTypeConfiguration<GamePlayer>
{
    public void Configure(EntityTypeBuilder<GamePlayer> builder)
    {
        builder.ToTable("game_players", "nba", table =>
        {
            table.HasCheckConstraint("game_players_participation_status_check", "(participation_status = ANY (ARRAY['played'::text, 'dnp'::text, 'dnd'::text, 'inactive'::text, 'unknown'::text]))");
        });
        builder.HasKey(x => new { x.GameId, x.PlayerId }).HasName("game_players_pkey");
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.PlayerId).HasColumnName("player_id").HasColumnType("bigint");
        builder.Property(x => x.TeamSeasonId).HasColumnName("team_season_id").HasColumnType("bigint");
        builder.Property(x => x.ParticipationStatus).HasColumnName("participation_status").HasColumnType("text").IsRequired();
        builder.Property(x => x.StatusRaw).HasColumnName("status_raw").HasColumnType("text");
        builder.Property(x => x.IsStarter).HasColumnName("is_starter").HasColumnType("boolean");
        builder.HasOne<GameTeam>().WithMany().HasForeignKey(x => new { x.GameId, x.TeamSeasonId }).HasPrincipalKey(x => new { x.GameId, x.TeamSeasonId }).OnDelete(DeleteBehavior.NoAction).HasConstraintName("game_players_game_id_team_season_id_fkey");
        builder.HasAlternateKey(x => new { x.GameId, x.TeamSeasonId, x.PlayerId }).HasName("game_players_game_id_team_season_id_player_id_key");
        builder.HasOne<Player>().WithMany().HasForeignKey(x => x.PlayerId).HasPrincipalKey(x => x.PlayerId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("game_players_player_id_fkey");
        builder.HasIndex(x => new { x.PlayerId, x.GameId }).HasDatabaseName("game_players_player_idx");
    }
}

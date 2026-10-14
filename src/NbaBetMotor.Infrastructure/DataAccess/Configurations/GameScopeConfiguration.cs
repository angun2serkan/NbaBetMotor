using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NbaBetMotor.Domain.Entities;

namespace NbaBetMotor.Infrastructure.DataAccess.Configurations;

internal sealed class GameScopeConfiguration : IEntityTypeConfiguration<GameScope>
{
    public void Configure(EntityTypeBuilder<GameScope> builder)
    {
        builder.ToTable("game_scopes", "nba", table =>
        {
            table.HasCheckConstraint("game_scopes_check", "((duration_seconds IS NULL) OR ((scope_no = 0) AND ((duration_seconds)::integer >= 2880) AND ((((duration_seconds)::integer - 2880) % 300) = 0)) OR (((scope_no >= 1) AND (scope_no <= 4)) AND ((duration_seconds)::integer = 720)) OR ((scope_no >= 5) AND ((duration_seconds)::integer = 300)))");
            table.HasCheckConstraint("game_scopes_scope_no_check", "(scope_no >= 0)");
        });
        builder.HasKey(x => new { x.GameId, x.ScopeNo }).HasName("game_scopes_pkey");
        builder.Ignore(x => x.Label);
        builder.Property(x => x.GameId).HasColumnName("game_id").HasColumnType("bigint");
        builder.Property(x => x.ScopeNo).HasColumnName("scope_no").HasColumnType("smallint");
        builder.Property<string>("StoredLabel").HasColumnName("label").HasColumnType("text").HasComputedColumnSql("\nCASE\n    WHEN (scope_no = 0) THEN 'GAME'::text\n    WHEN (scope_no <= 4) THEN ('Q'::text || (scope_no)::text)\n    ELSE ('OT'::text || ((scope_no - 4))::text)\nEND", stored: true);
        builder.Property(x => x.DurationSeconds).HasColumnName("duration_seconds").HasColumnType("nba.stat_count");
        builder.HasOne<Game>().WithMany().HasForeignKey(x => x.GameId).HasPrincipalKey(x => x.GameId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("game_scopes_game_id_fkey");
    }
}

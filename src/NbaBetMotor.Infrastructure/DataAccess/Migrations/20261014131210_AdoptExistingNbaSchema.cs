using System.Text;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations;

public partial class AdoptExistingNbaSchema : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        var schema = Resource("InitialNbaSchema.sql");
        var expected = Resource("ExpectedNbaSchema.json");
        var aligned = Resource("ExpectedAlignedNbaSchema.json");
        var signature = Resource("NbaSchemaSignature.sql").Trim().TrimEnd(';');
        migrationBuilder.Sql($"""
            SET LOCAL search_path = pg_catalog, public;
            DO $nba_baseline$
            DECLARE
                actual jsonb;
                expected jsonb := $nba_expected${expected}$nba_expected$::jsonb;
            BEGIN
                IF to_regclass('nba.seasons') IS NULL THEN
                    IF EXISTS (SELECT 1 FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                               WHERE n.nspname='nba' AND c.relkind IN ('r','v','S') AND c.relname<>'__EFMigrationsHistory')
                       OR EXISTS (SELECT 1 FROM pg_type t JOIN pg_namespace n ON n.oid=t.typnamespace
                                  WHERE n.nspname='nba' AND t.typtype='d') THEN
                        RAISE EXCEPTION 'The NBA schema is incomplete. Restore the expected schema before adopting EF migrations.';
                    END IF;
                    EXECUTE $nba_schema${schema}$nba_schema$;
                END IF;
                PERFORM set_config('search_path', 'pg_catalog, public', true);
                SELECT signature INTO actual FROM ({signature}) AS schema_result(signature);
                IF actual IS DISTINCT FROM expected AND actual IS DISTINCT FROM $nba_aligned${aligned}$nba_aligned$::jsonb THEN
                    RAISE EXCEPTION 'The NBA schema does not match the migration baseline. No existing data or schema was changed.';
                END IF;
            END;
            $nba_baseline$;
            """);
        migrationBuilder.Sql(Resource("AlignUniqueIndexes.sql"));
    }

    // This baseline can adopt a populated warehouse. Reverting it must never drop those records.
    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("The adopted NBA baseline cannot be reverted. Later migrations can be reverted individually.");

    private static string Resource(string name)
    {
        using var stream = typeof(AdoptExistingNbaSchema).Assembly.GetManifestResourceStream(
            "NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql." + name)
            ?? throw new InvalidOperationException("Missing immutable baseline resource: " + name);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}

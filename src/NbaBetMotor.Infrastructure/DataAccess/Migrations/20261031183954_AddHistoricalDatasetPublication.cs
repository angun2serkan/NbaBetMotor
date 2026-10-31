using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NbaBetMotor.Infrastructure.DataAccess.Migrations
{
    /// <inheritdoc />
    public partial class AddHistoricalDatasetPublication : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Sql.HistoricalDatasetPublicationGuards.InstallSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $guard$ BEGIN
                    IF EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE status='succeeded')
                        OR EXISTS(SELECT 1 FROM ml.historical_player_datasets d
                            WHERE d.status='published' AND EXISTS(
                                SELECT 1 FROM ml.historical_dataset_jobs j WHERE j.dataset_id=d.dataset_id)) THEN
                        RAISE EXCEPTION 'Cannot remove historical publication integrity while publication audit exists' USING ERRCODE='23514';
                    END IF;
                END $guard$;
                """);
            migrationBuilder.Sql(Sql.HistoricalDatasetPublicationGuards.RemoveSql);
            migrationBuilder.Sql(Sql.HistoricalDatasetPublicationGuards.PreviousJobGuardSql);
        }
    }
}

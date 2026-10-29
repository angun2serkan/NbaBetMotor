namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Forward-only extension of the installed exclusion function; earlier migration SQL stays unchanged.</summary>
public static class PlayerCardDailyReviewExclusionGuards
{
    // Reuse the exact reviewed evidence/roster/sealing checks; only the annual-only restriction changes.
    private static readonly string OriginalFunctions = PlayerCardReviewExclusionGuards.InstallSql[
        ..PlayerCardReviewExclusionGuards.InstallSql.IndexOf("CREATE TRIGGER card_review_exclusions_snapshot", StringComparison.Ordinal)];

    public static readonly string InstallSql = OriginalFunctions.Replace(
        "       OR (NEW.review_policy = 'exclude_pending_reviews_v1' AND NEW.kind <> 'annual')\n", "",
        StringComparison.Ordinal);

    public static readonly string RemoveSql = OriginalFunctions;
}

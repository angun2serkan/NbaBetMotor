namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Versions complete review exclusion without reinterpreting older frozen roster catalogues.</summary>
public static class HistoricalFullReviewExclusionGuards
{
    public static string InstallSql => SourceGuardSql + "\n" + CatalogueGuardSql + "\n" + DatasetGuardSql;

    public static string RemoveSql => Function("historical_card_source_guard") + "\n"
        + Function("historical_card_source_game_guard") + "\n" + Function("historical_player_dataset_guard");

    public const string RefuseAuditDowngradeSql = """
DO $guard$ BEGIN
    IF EXISTS(SELECT 1 FROM ml.historical_card_sources WHERE exclusion_policy <> 'retain_review_rosters_v1')
       OR EXISTS(SELECT 1 FROM ml.historical_player_datasets WHERE contract_version = 'historical-player-day-v2') THEN
        RAISE EXCEPTION 'Cannot remove full review exclusion while versioned source or dataset audit exists' USING ERRCODE='23514';
    END IF;
END $guard$;
""";

    private static string SourceGuardSql => ReplaceRequired(Function("historical_card_source_guard"),
        "    IF TG_OP = 'UPDATE' THEN\n        SELECT COALESCE(array_agg(game_id ORDER BY game_id), ARRAY[]::bigint[])",
        """
    IF (NEW.exclusion_policy = 'exclude_review_games_v2'
        AND (snapshot_row.review_policy <> 'exclude_pending_reviews_v1'
            OR snapshot_row.evidence_json #>> '{callerAttestationEvidence,historicalExclusionPolicy}'
                IS DISTINCT FROM 'exclude_review_games_v2'))
       OR (NEW.exclusion_policy = 'retain_review_rosters_v1'
        AND COALESCE(snapshot_row.evidence_json #>> '{callerAttestationEvidence,historicalExclusionPolicy}',
            'retain_review_rosters_v1') <> 'retain_review_rosters_v1') THEN
        RAISE EXCEPTION 'Historical exclusion policy must match the frozen raw snapshot attestation' USING ERRCODE='23514';
    END IF;

    IF TG_OP = 'UPDATE' AND NEW.exclusion_policy = 'exclude_review_games_v2' AND (
        SELECT COALESCE(array_agg(DISTINCT roster.player_id ORDER BY roster.player_id), ARRAY[]::bigint[])
        FROM ml.historical_card_source_games game
        CROSS JOIN LATERAL unnest(game.roster_player_ids) roster(player_id)
        WHERE game.source_id=NEW.source_id
    ) IS DISTINCT FROM (
        SELECT COALESCE(array_agg(DISTINCT player_id ORDER BY player_id), ARRAY[]::bigint[])
        FROM ml.card_input_rows WHERE snapshot_id=NEW.snapshot_id
    ) THEN
        RAISE EXCEPTION 'Fully excluded review rosters cannot contribute to the source player universe' USING ERRCODE='23514';
    END IF;

    IF TG_OP = 'UPDATE' THEN
        SELECT COALESCE(array_agg(game_id ORDER BY game_id), ARRAY[]::bigint[])
""");

    private static string CatalogueGuardSql
    {
        get
        {
            var sql = ReplaceRequired(Function("historical_card_source_game_guard"),
                "    IF excluded THEN\n        SELECT COALESCE(array_agg(value::bigint ORDER BY value::bigint), ARRAY[]::bigint[])",
                """
    IF excluded AND source_row.exclusion_policy = 'exclude_review_games_v2' THEN
        expected_roster := ARRAY[]::bigint[];
    ELSIF excluded THEN
        SELECT COALESCE(array_agg(value::bigint ORDER BY value::bigint), ARRAY[]::bigint[])
""");
            return ReplaceRequired(sql,
                "NOT ml.card_storage_ids_valid(NEW.roster_player_ids, false)",
                "NOT ml.card_storage_ids_valid(NEW.roster_player_ids, excluded AND source_row.exclusion_policy = 'exclude_review_games_v2')");
        }
    }

    private static string DatasetGuardSql => ReplaceRequired(Function("historical_player_dataset_guard"),
        "    SELECT * INTO reference_row FROM ml.card_publications WHERE publication_id = NEW.reference_publication_id;",
        """
    IF NEW.contract_version IS DISTINCT FROM (CASE WHEN source_row.exclusion_policy='exclude_review_games_v2'
        THEN 'historical-player-day-v2' ELSE 'historical-player-day-v1' END) THEN
        RAISE EXCEPTION 'Historical dataset contract must match its frozen source exclusion policy' USING ERRCODE='23514';
    END IF;
    SELECT * INTO reference_row FROM ml.card_publications WHERE publication_id = NEW.reference_publication_id;
""");

    private static string Function(string name)
    {
        var sql = HistoricalDatasetSourceGuards.InstallSql;
        var marker = "CREATE OR REPLACE FUNCTION ml." + name + "()";
        var start = sql.IndexOf(marker, StringComparison.Ordinal);
        if (start < 0) throw new InvalidOperationException("Original historical guard was not found: " + name);
        var end = sql.IndexOf("$guard$;", start, StringComparison.Ordinal);
        if (end < 0) throw new InvalidOperationException("Original historical guard is incomplete: " + name);
        return sql[start..(end + "$guard$;".Length)];
    }

    private static string ReplaceRequired(string sql, string before, string after)
    {
        var start = sql.IndexOf(before, StringComparison.Ordinal);
        if (start < 0 || sql.IndexOf(before, start + before.Length, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException("Historical exclusion guard replacement must match exactly once.");
        return sql.Replace(before, after, StringComparison.Ordinal);
    }
}

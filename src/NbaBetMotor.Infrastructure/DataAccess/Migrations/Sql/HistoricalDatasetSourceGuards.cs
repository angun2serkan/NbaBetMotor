namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Shared frozen source, prefix universe and historical dataset manifest lifecycle.</summary>
public static class HistoricalDatasetSourceGuards
{
    public const string InstallSql = """
CREATE OR REPLACE FUNCTION ml.historical_expected_players(source_key bigint, reference_key bigint, cutoff date)
RETURNS TABLE(player_id bigint) LANGUAGE sql STABLE PARALLEL SAFE AS $guard$
    SELECT item.player_id
    FROM ml.card_publication_items item
    WHERE item.publication_id = reference_key
    UNION
    SELECT roster.player_id
    FROM ml.historical_card_source_games game
    CROSS JOIN LATERAL unnest(game.roster_player_ids) AS roster(player_id)
    WHERE game.source_id = source_key AND game.game_date < cutoff;
$guard$;

CREATE OR REPLACE FUNCTION ml.historical_card_source_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    snapshot_row ml.card_input_snapshots%ROWTYPE;
    catalogue_ids bigint[];
    actual_observation_count bigint;
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF OLD.status = 'ready' THEN
            RAISE EXCEPTION 'A sealed historical season source cannot be deleted' USING ERRCODE = '23514';
        END IF;
        RETURN OLD;
    END IF;
    IF TG_OP = 'UPDATE' THEN
        IF OLD.status <> 'capturing' OR NEW.status <> 'ready' OR NEW.sealed_at IS NULL
           OR (to_jsonb(NEW) - ARRAY['status','sealed_at']) IS DISTINCT FROM
              (to_jsonb(OLD) - ARRAY['status','sealed_at']) THEN
            RAISE EXCEPTION 'Historical sources only permit their capturing-to-ready seal' USING ERRCODE = '23514';
        END IF;
    ELSIF NEW.status <> 'capturing' OR NEW.sealed_at IS NOT NULL THEN
        RAISE EXCEPTION 'Historical sources must first be inserted unsealed' USING ERRCODE = '23514';
    END IF;

    SELECT * INTO snapshot_row FROM ml.card_input_snapshots WHERE snapshot_id = NEW.snapshot_id;
    IF NOT FOUND OR snapshot_row.status <> 'ready' OR snapshot_row.kind <> 'annual'
       OR snapshot_row.season_end_year <> NEW.season_end_year
       OR snapshot_row.as_of_date_exclusive IS NOT NULL
       OR snapshot_row.source_coverage <> 'complete' OR snapshot_row.quality_status <> 'accepted'
       OR NOT snapshot_row.is_season_closed
       OR NOT ml.card_storage_same_ids(snapshot_row.game_ids, snapshot_row.expected_game_ids)
       OR NOT ml.card_storage_same_ids(snapshot_row.player_ids, snapshot_row.expected_player_ids)
       OR NEW.source_hash <> snapshot_row.input_hash THEN
        RAISE EXCEPTION 'Historical sources require the exact full sealed raw target-season snapshot' USING ERRCODE = '23514';
    END IF;

    IF TG_OP = 'UPDATE' THEN
        SELECT COALESCE(array_agg(game_id ORDER BY game_id), ARRAY[]::bigint[])
        INTO catalogue_ids FROM ml.historical_card_source_games WHERE source_id = NEW.source_id;
        SELECT count(*) INTO actual_observation_count
        FROM ml.card_input_rows WHERE snapshot_id = NEW.snapshot_id;
        IF NEW.game_count <> cardinality(catalogue_ids)
           OR NOT ml.card_storage_same_ids(catalogue_ids, snapshot_row.game_ids)
           OR NEW.observation_count <> actual_observation_count THEN
            RAISE EXCEPTION 'Historical source seal requires its complete frozen catalogue and observation counts' USING ERRCODE = '23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.historical_card_source_game_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    source_row ml.historical_card_sources%ROWTYPE;
    snapshot_row ml.card_input_snapshots%ROWTYPE;
    exclusion jsonb;
    expected_roster bigint[];
    sorted_roster bigint[];
    excluded boolean;
BEGIN
    -- This is the same row lock used when the source seals, not only an FK key-share lock.
    SELECT * INTO source_row FROM ml.historical_card_sources WHERE source_id = NEW.source_id FOR UPDATE;
    IF NOT FOUND OR source_row.status <> 'capturing' THEN
        RAISE EXCEPTION 'Historical catalogue rows require a capturing source' USING ERRCODE = '23514';
    END IF;
    SELECT * INTO snapshot_row FROM ml.card_input_snapshots WHERE snapshot_id = source_row.snapshot_id;
    IF NOT (NEW.game_id = ANY(snapshot_row.game_ids)) OR NOT EXISTS (
        SELECT 1 FROM nba.games game JOIN nba.seasons season ON season.season_id = game.season_id
        WHERE game.game_id = NEW.game_id AND game.game_date = NEW.game_date
          AND season.end_year = source_row.season_end_year
          AND game.status = 'final' AND game.game_type = 'regular_season'
          AND game.counts_toward_regular_season
    ) OR EXISTS (
        SELECT 1 FROM ml.card_input_rows input_row
        WHERE input_row.snapshot_id = source_row.snapshot_id AND input_row.game_id = NEW.game_id
          AND input_row.game_date <> NEW.game_date
    ) THEN
        RAISE EXCEPTION 'Historical catalogue game must match its frozen canonical season and date' USING ERRCODE = '23514';
    END IF;

    SELECT value INTO exclusion FROM jsonb_array_elements(snapshot_row.excluded_games_json) AS item(value)
    WHERE (value ->> 'gameId')::bigint = NEW.game_id;
    excluded := FOUND;
    IF excluded THEN
        SELECT COALESCE(array_agg(value::bigint ORDER BY value::bigint), ARRAY[]::bigint[])
        INTO expected_roster FROM jsonb_array_elements_text(exclusion -> 'playerIds') AS item(value);
    ELSE
        SELECT COALESCE(array_agg(player_id ORDER BY player_id), ARRAY[]::bigint[])
        INTO expected_roster FROM ml.card_input_rows
        WHERE snapshot_id = source_row.snapshot_id AND game_id = NEW.game_id;
    END IF;
    SELECT COALESCE(array_agg(player_id ORDER BY player_id), ARRAY[]::bigint[])
    INTO sorted_roster FROM unnest(NEW.roster_player_ids) AS item(player_id);
    IF NEW.is_excluded IS DISTINCT FROM excluded
       OR NOT ml.card_storage_ids_valid(NEW.roster_player_ids, false)
       OR NEW.roster_player_ids IS DISTINCT FROM sorted_roster
       OR NOT ml.card_storage_same_ids(NEW.roster_player_ids, expected_roster)
       OR EXISTS (SELECT 1 FROM unnest(NEW.roster_player_ids) AS item(player_id)
                  WHERE NOT EXISTS (SELECT 1 FROM nba.players player WHERE player.player_id = item.player_id)) THEN
        RAISE EXCEPTION 'Historical catalogue roster and exclusion must match the sealed snapshot evidence' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.historical_player_dataset_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    source_row ml.historical_card_sources%ROWTYPE;
    reference_row ml.card_publications%ROWTYPE;
    profile_row ml.card_calculation_profiles%ROWTYPE;
    expected_dates date[];
    actual_dates date[];
    expected_players bigint;
    actual_players bigint;
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF OLD.status = 'published' THEN
            RAISE EXCEPTION 'A published historical dataset cannot be deleted' USING ERRCODE = '23514';
        END IF;
        RETURN OLD;
    END IF;
    IF TG_OP = 'UPDATE' THEN
        IF OLD.status = 'published'
           OR (to_jsonb(NEW) - ARRAY['status','published_at','manifest_hash']) IS DISTINCT FROM
              (to_jsonb(OLD) - ARRAY['status','published_at','manifest_hash'])
           OR (NEW.status = 'published' AND OLD.status <> 'building')
           OR NEW.status NOT IN ('building','failed','published') THEN
            RAISE EXCEPTION 'Historical dataset identity is fixed and published datasets are immutable' USING ERRCODE = '23514';
        END IF;
    ELSIF NEW.status <> 'building' OR NEW.published_at IS NOT NULL OR NEW.manifest_hash IS NOT NULL THEN
        RAISE EXCEPTION 'Historical datasets must first be inserted as unpublished building versions' USING ERRCODE = '23514';
    END IF;
    IF NEW.status <> 'published' AND (NEW.published_at IS NOT NULL OR NEW.manifest_hash IS NOT NULL) THEN
        RAISE EXCEPTION 'Only a published historical dataset may carry publication evidence' USING ERRCODE = '23514';
    END IF;

    SELECT * INTO source_row FROM ml.historical_card_sources WHERE source_id = NEW.source_id FOR UPDATE;
    IF NOT FOUND OR source_row.status <> 'ready' OR source_row.season_end_year <> NEW.season_end_year THEN
        RAISE EXCEPTION 'Historical dataset source must be the sealed target season' USING ERRCODE = '23514';
    END IF;
    SELECT * INTO reference_row FROM ml.card_publications WHERE publication_id = NEW.reference_publication_id;
    IF NOT FOUND OR reference_row.status <> 'published' OR reference_row.kind <> 'annual'
       OR reference_row.publication_scope <> 'full' OR reference_row.season_end_year <> NEW.season_end_year - 1 THEN
        RAISE EXCEPTION 'Historical dataset reference must be the full published previous-season annual manifest' USING ERRCODE = '23514';
    END IF;
    SELECT * INTO profile_row FROM ml.card_calculation_profiles WHERE profile_id = NEW.profile_id;
    IF NOT FOUND OR profile_row.kind <> 'daily' THEN
        RAISE EXCEPTION 'Historical datasets require a daily calculation profile' USING ERRCODE = '23514';
    END IF;
    SELECT COALESCE(array_agg(game_date ORDER BY game_date), ARRAY[]::date[])
    INTO expected_dates FROM (
        SELECT DISTINCT game_date FROM ml.historical_card_source_games
        WHERE source_id = NEW.source_id AND game_date BETWEEN NEW.from_date AND NEW.to_date
    ) AS days;
    SELECT COALESCE(sum((SELECT count(*) FROM ml.historical_expected_players(
        NEW.source_id, NEW.reference_publication_id, day_date))), 0)
    INTO expected_players FROM unnest(expected_dates) AS days(day_date);
    IF NEW.expected_day_count <> cardinality(expected_dates)
       OR NEW.expected_player_day_count <> expected_players THEN
        RAISE EXCEPTION 'Historical dataset expected coverage must match its frozen dates and prefix player universes' USING ERRCODE = '23514';
    END IF;

    IF NEW.status = 'published' THEN
        IF NEW.published_at IS NULL OR NEW.manifest_hash IS NULL THEN
            RAISE EXCEPTION 'Historical dataset publication requires a timestamp and manifest hash' USING ERRCODE = '23514';
        END IF;
        SELECT COALESCE(array_agg(as_of_date_exclusive ORDER BY as_of_date_exclusive), ARRAY[]::date[])
        INTO actual_dates FROM ml.historical_dataset_days WHERE dataset_id = NEW.dataset_id;
        SELECT count(*) INTO actual_players FROM ml.historical_player_days WHERE dataset_id = NEW.dataset_id;
        IF actual_dates IS DISTINCT FROM expected_dates
           OR EXISTS (SELECT 1 FROM ml.historical_dataset_days WHERE dataset_id = NEW.dataset_id AND status <> 'ready')
           OR actual_players <> NEW.expected_player_day_count THEN
            RAISE EXCEPTION 'Historical dataset publication requires every expected sealed day and player result' USING ERRCODE = '23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE TRIGGER historical_card_sources_lifecycle BEFORE INSERT OR UPDATE OR DELETE ON ml.historical_card_sources
    FOR EACH ROW EXECUTE FUNCTION ml.historical_card_source_guard();
CREATE TRIGGER historical_card_source_games_insert BEFORE INSERT ON ml.historical_card_source_games
    FOR EACH ROW EXECUTE FUNCTION ml.historical_card_source_game_guard();
CREATE TRIGGER historical_card_source_games_immutable BEFORE UPDATE OR DELETE ON ml.historical_card_source_games
    FOR EACH ROW EXECUTE FUNCTION ml.card_storage_immutable_change();
CREATE TRIGGER historical_player_datasets_lifecycle BEFORE INSERT OR UPDATE OR DELETE ON ml.historical_player_datasets
    FOR EACH ROW EXECUTE FUNCTION ml.historical_player_dataset_guard();
""";

    public const string RemoveSql = """
DROP TRIGGER IF EXISTS historical_player_datasets_lifecycle ON ml.historical_player_datasets;
DROP TRIGGER IF EXISTS historical_card_source_games_immutable ON ml.historical_card_source_games;
DROP TRIGGER IF EXISTS historical_card_source_games_insert ON ml.historical_card_source_games;
DROP TRIGGER IF EXISTS historical_card_sources_lifecycle ON ml.historical_card_sources;
DROP FUNCTION IF EXISTS ml.historical_player_dataset_guard();
DROP FUNCTION IF EXISTS ml.historical_card_source_game_guard();
DROP FUNCTION IF EXISTS ml.historical_card_source_guard();
DROP FUNCTION IF EXISTS ml.historical_expected_players(bigint, bigint, date);
""";
}

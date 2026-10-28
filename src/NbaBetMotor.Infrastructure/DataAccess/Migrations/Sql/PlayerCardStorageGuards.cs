namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Database lifecycle and cross-record binding rules for frozen player-card artifacts.</summary>
public static class PlayerCardStorageGuards
{
    public const string InstallSql = """
CREATE OR REPLACE FUNCTION ml.card_storage_ids_valid(ids bigint[], allow_empty boolean)
RETURNS boolean LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $guard$
    SELECT ids IS NOT NULL AND COALESCE(array_ndims(ids), 1) = 1
       AND (allow_empty OR cardinality(ids) > 0)
       AND NOT EXISTS (SELECT 1 FROM unnest(ids) AS item(id) WHERE id IS NULL OR id <= 0)
       AND cardinality(ids) = (SELECT count(DISTINCT id) FROM unnest(ids) AS item(id));
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_same_ids(left_ids bigint[], right_ids bigint[])
RETURNS boolean LANGUAGE sql IMMUTABLE PARALLEL SAFE AS $guard$
    SELECT COALESCE(left_ids @> right_ids AND right_ids @> left_ids
        AND cardinality(left_ids) = cardinality(right_ids), false);
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_immutable_change()
RETURNS trigger LANGUAGE plpgsql AS $guard$
BEGIN
    RAISE EXCEPTION 'Frozen card artifact %.% cannot be changed or deleted', TG_TABLE_SCHEMA, TG_TABLE_NAME
        USING ERRCODE = '23514';
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_snapshot_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF OLD.status = 'ready' THEN
            RAISE EXCEPTION 'A sealed card input snapshot cannot be deleted' USING ERRCODE = '23514';
        END IF;
        RETURN OLD;
    END IF;
    IF TG_OP = 'UPDATE' THEN
        IF OLD.status <> 'capturing' OR NEW.status <> 'ready'
           OR (to_jsonb(NEW) - 'status') IS DISTINCT FROM (to_jsonb(OLD) - 'status') THEN
            RAISE EXCEPTION 'A snapshot only permits its capturing-to-ready seal' USING ERRCODE = '23514';
        END IF;
        RETURN NEW;
    END IF;
    IF NEW.status <> 'capturing'
       OR NOT ml.card_storage_ids_valid(NEW.player_ids, false)
       OR NOT ml.card_storage_ids_valid(NEW.game_ids, true)
       OR (NEW.expected_game_ids IS NOT NULL AND NOT ml.card_storage_ids_valid(NEW.expected_game_ids, true))
       OR (NEW.expected_player_ids IS NOT NULL AND (NOT ml.card_storage_ids_valid(NEW.expected_player_ids, false)
           OR NOT (NEW.player_ids <@ NEW.expected_player_ids)))
       OR (NEW.source_coverage = 'complete' AND NOT ml.card_storage_same_ids(NEW.game_ids, NEW.expected_game_ids))
       OR (NEW.is_season_closed AND (NEW.kind <> 'annual' OR NEW.source_coverage <> 'complete')) THEN
        RAISE EXCEPTION 'Invalid initial card snapshot scope, catalogue or lifecycle' USING ERRCODE = '23514';
    END IF;
    IF EXISTS (SELECT 1 FROM unnest(NEW.player_ids) AS item(id)
               WHERE NOT EXISTS (SELECT 1 FROM nba.players p WHERE p.player_id = item.id)) THEN
        RAISE EXCEPTION 'Snapshot player universe contains an unknown canonical player' USING ERRCODE = '23514';
    END IF;
    IF EXISTS (SELECT 1 FROM unnest(NEW.expected_player_ids) AS item(id)
               WHERE NOT EXISTS (SELECT 1 FROM nba.players p WHERE p.player_id = item.id)) THEN
        RAISE EXCEPTION 'Expected player universe contains an unknown canonical player' USING ERRCODE = '23514';
    END IF;
    IF EXISTS (
        SELECT 1 FROM unnest(NEW.game_ids) AS item(id) WHERE NOT EXISTS (
            SELECT 1 FROM nba.games game JOIN nba.seasons season ON season.season_id = game.season_id
            WHERE game.game_id = item.id AND season.end_year = NEW.season_end_year
              AND game.status = 'final' AND game.game_type = 'regular_season' AND game.counts_toward_regular_season
              AND (NEW.as_of_date_exclusive IS NULL OR game.game_date < NEW.as_of_date_exclusive)
        )
    ) THEN
        RAISE EXCEPTION 'Snapshot game universe contains an ineligible canonical game' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_input_row_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    parent ml.card_input_snapshots%ROWTYPE;
BEGIN
    -- The parent lock serializes child insertion against sealing; FK key-share alone does not.
    SELECT * INTO parent FROM ml.card_input_snapshots WHERE snapshot_id = NEW.snapshot_id FOR UPDATE;
    IF NOT FOUND OR parent.status <> 'capturing'
       OR NOT (NEW.player_id = ANY(parent.player_ids)) OR NOT (NEW.game_id = ANY(parent.game_ids))
       OR NEW.game_date < make_date(parent.season_end_year - 1, 10, 1)
       OR NEW.game_date >= make_date(parent.season_end_year, 10, 1)
       OR (parent.kind = 'daily' AND NEW.game_date >= parent.as_of_date_exclusive) THEN
        RAISE EXCEPTION 'Input row is outside its capturing snapshot scope' USING ERRCODE = '23514';
    END IF;
    IF NOT EXISTS (
        SELECT 1 FROM nba.game_players gp
        JOIN nba.team_seasons team ON team.team_season_id = gp.team_season_id
        JOIN nba.games game ON game.game_id = gp.game_id
        JOIN nba.seasons season ON season.season_id = game.season_id
        WHERE gp.game_id = NEW.game_id AND gp.player_id = NEW.player_id
          AND gp.team_season_id = NEW.team_season_id AND team.franchise_id = NEW.franchise_id
          AND season.end_year = parent.season_end_year AND game.game_date = NEW.game_date
          AND game.status = 'final' AND game.game_type = 'regular_season' AND game.counts_toward_regular_season
    ) THEN
        RAISE EXCEPTION 'Input row canonical game/player/team binding is invalid' USING ERRCODE = '23514';
    END IF;
    IF NEW.input_json -> 'playerId' IS DISTINCT FROM to_jsonb(NEW.player_id)
       OR NEW.input_json -> 'gameId' IS DISTINCT FROM to_jsonb(NEW.game_id)
       OR NEW.input_json -> 'franchiseId' IS DISTINCT FROM to_jsonb(NEW.franchise_id)
       OR NEW.input_json -> 'teamSeasonId' IS DISTINCT FROM to_jsonb(NEW.team_season_id)
       OR NEW.input_json -> 'seasonEndYear' IS DISTINCT FROM to_jsonb(parent.season_end_year)
       OR NEW.input_json -> 'gameDate' IS DISTINCT FROM to_jsonb(to_char(NEW.game_date, 'YYYY-MM-DD'))
       OR NEW.input_json -> 'isFinal' IS DISTINCT FROM 'true'::jsonb
       OR NEW.input_json -> 'countsTowardRegularSeason' IS DISTINCT FROM 'true'::jsonb
       OR NEW.input_json -> 'gameType' IS DISTINCT FROM '"regular_season"'::jsonb
       OR jsonb_typeof(NEW.input_json -> 'periods') IS DISTINCT FROM 'array' THEN
        RAISE EXCEPTION 'Input JSON identifiers or scope disagree with typed columns' USING ERRCODE = '23514';
    END IF;
    IF jsonb_array_length(NEW.input_json -> 'periods') <> 4 OR EXISTS (
        SELECT 1 FROM jsonb_array_elements(NEW.input_json -> 'periods') AS item(period)
        WHERE NOT (period -> 'scopeNo' IN ('1'::jsonb, '2'::jsonb, '3'::jsonb, '4'::jsonb))
           OR jsonb_typeof(period -> 'scopeNo') IS DISTINCT FROM 'number'
           OR jsonb_typeof(period -> 'stats') IS DISTINCT FROM 'object'
           OR jsonb_typeof(period -> 'hasCompleteCoverage') IS DISTINCT FROM 'boolean'
    ) OR (SELECT count(DISTINCT period -> 'scopeNo')
          FROM jsonb_array_elements(NEW.input_json -> 'periods') AS item(period)) <> 4 THEN
        RAISE EXCEPTION 'Input JSON must contain exactly Q1-Q4 observations' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_result_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    snapshot_row ml.card_input_snapshots%ROWTYPE;
    profile_row ml.card_calculation_profiles%ROWTYPE;
    annual_row ml.player_season_cards%ROWTYPE;
    result_kind text;
    expected_dependency text;
BEGIN
    result_kind := CASE WHEN TG_TABLE_NAME = 'player_season_cards' THEN 'annual' ELSE 'daily' END;
    SELECT * INTO snapshot_row FROM ml.card_input_snapshots WHERE snapshot_id = NEW.snapshot_id;
    IF NOT FOUND OR snapshot_row.status <> 'ready' OR snapshot_row.kind <> result_kind
       OR snapshot_row.season_end_year <> NEW.season_end_year
       OR NOT (NEW.player_id = ANY(snapshot_row.player_ids))
       OR NEW.input_hash <> snapshot_row.input_hash THEN
        RAISE EXCEPTION 'Card result does not match a sealed input snapshot' USING ERRCODE = '23514';
    END IF;
    SELECT * INTO profile_row FROM ml.card_calculation_profiles WHERE profile_id = NEW.profile_id;
    IF NOT FOUND OR profile_row.kind <> result_kind
       OR NEW.payload_json -> 'playerId' IS DISTINCT FROM to_jsonb(NEW.player_id)
       OR NEW.payload_json -> 'profileVersion' IS DISTINCT FROM to_jsonb(profile_row.version)
       OR NEW.payload_json -> 'calculatorVersion' IS DISTINCT FROM to_jsonb(profile_row.calculator_version) THEN
        RAISE EXCEPTION 'Result payload/profile binding is invalid' USING ERRCODE = '23514';
    END IF;
    IF result_kind = 'annual' THEN
        IF NOT snapshot_row.is_season_closed OR snapshot_row.as_of_date_exclusive IS NOT NULL
           OR NEW.payload_json -> 'seasonEndYear' IS DISTINCT FROM to_jsonb(NEW.season_end_year)
           OR NEW.payload_json -> 'isSeasonClosed' IS DISTINCT FROM 'true'::jsonb THEN
            RAISE EXCEPTION 'Annual result requires its closed reference season' USING ERRCODE = '23514';
        END IF;
    ELSE
        IF NEW.as_of_date_exclusive IS DISTINCT FROM snapshot_row.as_of_date_exclusive
           OR NEW.payload_json -> 'targetSeasonEndYear' IS DISTINCT FROM to_jsonb(NEW.season_end_year)
           OR NEW.payload_json -> 'asOfDateExclusive' IS DISTINCT FROM to_jsonb(to_char(NEW.as_of_date_exclusive, 'YYYY-MM-DD')) THEN
            RAISE EXCEPTION 'Daily result cutoff does not match its frozen prefix' USING ERRCODE = '23514';
        END IF;
        IF NEW.annual_card_id IS NULL THEN
            -- SHA256(UTF8('annual_reference_missing')); no pgcrypto extension is required.
            expected_dependency := '01754f5215a01f39489c9b76c68475245f435119b088b3d18ab8e493c1bb9001';
        ELSE
            SELECT * INTO annual_row FROM ml.player_season_cards WHERE card_id = NEW.annual_card_id;
            IF NOT FOUND OR annual_row.player_id <> NEW.player_id
               OR annual_row.season_end_year <> NEW.season_end_year - 1 THEN
                RAISE EXCEPTION 'Daily reference must be this player''s exact previous-season card' USING ERRCODE = '23514';
            END IF;
            expected_dependency := encode(sha256(convert_to('annual:' || annual_row.card_id::text || ':' || annual_row.result_hash, 'UTF8')), 'hex');
        END IF;
        IF NEW.annual_dependency_hash <> expected_dependency THEN
            RAISE EXCEPTION 'Daily dependency hash does not bind its exact annual revision' USING ERRCODE = '23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_assert_manifest_item(
    publication_row ml.card_publications, item_player_id bigint, item_annual_id bigint, item_daily_id bigint)
RETURNS void LANGUAGE plpgsql AS $guard$
DECLARE
    annual_row ml.player_season_cards%ROWTYPE;
    daily_row ml.player_season_daily_states%ROWTYPE;
    expected_annual_id bigint;
BEGIN
    IF NOT (item_player_id = ANY(publication_row.expected_player_ids)) THEN
        RAISE EXCEPTION 'Publication item is outside its expected player universe' USING ERRCODE = '23514';
    END IF;
    IF publication_row.kind = 'annual' THEN
        IF item_annual_id IS NULL OR item_daily_id IS NOT NULL THEN
            RAISE EXCEPTION 'Annual publication items require exactly one annual result' USING ERRCODE = '23514';
        END IF;
        SELECT * INTO annual_row FROM ml.player_season_cards WHERE card_id = item_annual_id;
        IF NOT FOUND OR annual_row.player_id <> item_player_id
           OR annual_row.season_end_year <> publication_row.season_end_year
           OR annual_row.snapshot_id <> publication_row.snapshot_id OR annual_row.profile_id <> publication_row.profile_id THEN
            RAISE EXCEPTION 'Annual publication item result has a different frozen scope' USING ERRCODE = '23514';
        END IF;
    ELSE
        IF item_daily_id IS NULL OR item_annual_id IS NOT NULL THEN
            RAISE EXCEPTION 'Daily publication items require exactly one daily result' USING ERRCODE = '23514';
        END IF;
        SELECT * INTO daily_row FROM ml.player_season_daily_states WHERE state_id = item_daily_id;
        IF NOT FOUND OR daily_row.player_id <> item_player_id
           OR daily_row.season_end_year <> publication_row.season_end_year
           OR daily_row.as_of_date_exclusive IS DISTINCT FROM publication_row.as_of_date_exclusive
           OR daily_row.snapshot_id <> publication_row.snapshot_id OR daily_row.profile_id <> publication_row.profile_id THEN
            RAISE EXCEPTION 'Daily publication item result has a different frozen scope' USING ERRCODE = '23514';
        END IF;
        expected_annual_id := NULL;
        IF publication_row.reference_publication_id IS NOT NULL THEN
            SELECT annual_card_id INTO expected_annual_id FROM ml.card_publication_items
            WHERE publication_id = publication_row.reference_publication_id AND player_id = item_player_id;
        END IF;
        IF daily_row.annual_card_id IS DISTINCT FROM expected_annual_id THEN
            RAISE EXCEPTION 'Daily item does not use the exact annual manifest reference' USING ERRCODE = '23514';
        END IF;
    END IF;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_publication_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    snapshot_row ml.card_input_snapshots%ROWTYPE;
    reference_row ml.card_publications%ROWTYPE;
    profile_kind text;
    item_players bigint[];
    item_row ml.card_publication_items%ROWTYPE;
BEGIN
    IF TG_OP = 'DELETE' THEN
        IF OLD.status = 'published' THEN
            RAISE EXCEPTION 'A published card manifest cannot be deleted' USING ERRCODE = '23514';
        END IF;
        RETURN OLD;
    END IF;
    IF TG_OP = 'UPDATE' THEN
        IF OLD.status <> 'draft' OR NEW.status <> 'published' OR NEW.published_at IS NULL
           OR (to_jsonb(NEW) - ARRAY['status','published_at']) IS DISTINCT FROM (to_jsonb(OLD) - ARRAY['status','published_at']) THEN
            RAISE EXCEPTION 'A manifest only permits its draft-to-published seal' USING ERRCODE = '23514';
        END IF;
    ELSIF NEW.status <> 'draft' OR NEW.published_at IS NOT NULL THEN
        RAISE EXCEPTION 'A publication must first be inserted as an unsealed draft' USING ERRCODE = '23514';
    END IF;
    SELECT * INTO snapshot_row FROM ml.card_input_snapshots WHERE snapshot_id = NEW.snapshot_id;
    IF NOT FOUND OR snapshot_row.status <> 'ready' OR snapshot_row.kind <> NEW.kind
       OR snapshot_row.season_end_year <> NEW.season_end_year
       OR snapshot_row.as_of_date_exclusive IS DISTINCT FROM NEW.as_of_date_exclusive
       OR NOT ml.card_storage_ids_valid(NEW.expected_player_ids, false)
       OR NOT (NEW.expected_player_ids <@ snapshot_row.player_ids)
       OR (NEW.publication_scope = 'full' AND NOT ml.card_storage_same_ids(NEW.expected_player_ids, snapshot_row.player_ids)) THEN
        RAISE EXCEPTION 'Publication family/player scope does not match its frozen snapshot' USING ERRCODE = '23514';
    END IF;
    SELECT kind INTO profile_kind FROM ml.card_calculation_profiles WHERE profile_id = NEW.profile_id;
    IF NOT FOUND OR profile_kind <> NEW.kind THEN
        RAISE EXCEPTION 'Publication calculation profile kind does not match' USING ERRCODE = '23514';
    END IF;
    IF NEW.reference_publication_id IS NOT NULL THEN
        SELECT * INTO reference_row FROM ml.card_publications WHERE publication_id = NEW.reference_publication_id;
        IF NOT FOUND OR NEW.kind <> 'daily' OR reference_row.status <> 'published'
           OR reference_row.kind <> 'annual' OR reference_row.publication_scope <> 'full'
           OR reference_row.season_end_year <> NEW.season_end_year - 1 THEN
            RAISE EXCEPTION 'Reference publication must be the full published previous-season annual manifest' USING ERRCODE = '23514';
        END IF;
    END IF;
    IF TG_OP = 'UPDATE' THEN
        IF snapshot_row.source_coverage <> 'complete' OR snapshot_row.quality_status <> 'accepted'
           OR NOT ml.card_storage_same_ids(snapshot_row.expected_game_ids, snapshot_row.game_ids)
           OR (NEW.kind = 'annual' AND NOT snapshot_row.is_season_closed) THEN
            RAISE EXCEPTION 'Source catalogue, quality and annual closure must be accepted before publication' USING ERRCODE = '23514';
        END IF;
        IF NEW.publication_scope = 'full' AND (snapshot_row.expected_player_ids IS NULL
           OR NULLIF(btrim(snapshot_row.player_universe_version), '') IS NULL
           OR NOT ml.card_storage_same_ids(snapshot_row.player_ids, snapshot_row.expected_player_ids)
           OR NOT ml.card_storage_same_ids(NEW.expected_player_ids, snapshot_row.expected_player_ids)) THEN
            RAISE EXCEPTION 'Full publication requires the complete explicitly attested player universe' USING ERRCODE = '23514';
        END IF;
        SELECT COALESCE(array_agg(player_id ORDER BY player_id), ARRAY[]::bigint[]) INTO item_players
        FROM ml.card_publication_items WHERE publication_id = NEW.publication_id;
        IF NOT ml.card_storage_same_ids(item_players, NEW.expected_player_ids) THEN
            RAISE EXCEPTION 'Actual publication items must equal the exact expected player set' USING ERRCODE = '23514';
        END IF;
        FOR item_row IN SELECT * FROM ml.card_publication_items WHERE publication_id = NEW.publication_id LOOP
            PERFORM ml.card_storage_assert_manifest_item(NEW::ml.card_publications,
                item_row.player_id, item_row.annual_card_id, item_row.daily_state_id);
        END LOOP;
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_publication_item_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    parent ml.card_publications%ROWTYPE;
BEGIN
    SELECT * INTO parent FROM ml.card_publications WHERE publication_id = NEW.publication_id FOR UPDATE;
    IF NOT FOUND OR parent.status <> 'draft' THEN
        RAISE EXCEPTION 'Publication items can only be inserted into an unsealed draft' USING ERRCODE = '23514';
    END IF;
    PERFORM ml.card_storage_assert_manifest_item(parent, NEW.player_id, NEW.annual_card_id, NEW.daily_state_id);
    RETURN NEW;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_head_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    target ml.card_publications%ROWTYPE;
    expected_key text;
BEGIN
    IF TG_OP = 'DELETE' THEN
        RAISE EXCEPTION 'Publication heads cannot be deleted' USING ERRCODE = '23514';
    END IF;
    SELECT * INTO target FROM ml.card_publications WHERE publication_id = NEW.publication_id;
    IF NOT FOUND OR target.status <> 'published' OR target.kind <> NEW.kind
       OR target.season_end_year <> NEW.season_end_year OR target.profile_id <> NEW.profile_id
       OR target.publication_scope <> NEW.publication_scope
       OR target.as_of_date_exclusive IS DISTINCT FROM NEW.as_of_date_exclusive
       OR (NEW.is_current AND (NEW.kind <> 'daily' OR NEW.publication_scope <> 'full')) THEN
        RAISE EXCEPTION 'Publication head requires a published artifact in exactly the same family' USING ERRCODE = '23514';
    END IF;
    expected_key := NEW.kind || ':' || NEW.season_end_year::text || ':' || NEW.profile_id::text || ':'
        || NEW.publication_scope || ':' || CASE WHEN NEW.is_current THEN 'current'
            WHEN NEW.kind = 'annual' THEN 'annual' ELSE to_char(NEW.as_of_date_exclusive, 'YYYY-MM-DD') END;
    IF NEW.head_key IS DISTINCT FROM expected_key THEN
        RAISE EXCEPTION 'Publication head key does not describe its typed family' USING ERRCODE = '23514';
    END IF;
    IF TG_OP = 'INSERT' THEN
        IF NEW.revision <> 1 THEN
            RAISE EXCEPTION 'A new publication head starts at revision one' USING ERRCODE = '23514';
        END IF;
    ELSIF (to_jsonb(NEW) - ARRAY['publication_id','revision','as_of_date_exclusive']) IS DISTINCT FROM
          (to_jsonb(OLD) - ARRAY['publication_id','revision','as_of_date_exclusive'])
       OR NEW.revision <> OLD.revision + 1
       OR (NOT NEW.is_current AND NEW.as_of_date_exclusive IS DISTINCT FROM OLD.as_of_date_exclusive)
       OR (NEW.is_current AND NEW.as_of_date_exclusive < OLD.as_of_date_exclusive) THEN
        RAISE EXCEPTION 'Head family is fixed, revision must advance and current date cannot regress' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.card_storage_curve_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
BEGIN
    IF NEW.kind = 'annual' THEN
        IF NEW.annual_card_id IS NULL OR NEW.daily_state_id IS NOT NULL OR NOT EXISTS (
            SELECT 1 FROM ml.player_season_cards card WHERE card.card_id = NEW.annual_card_id
              AND card.player_id = NEW.player_id AND card.season_end_year = NEW.season_end_year
        ) THEN
            RAISE EXCEPTION 'Annual curve owner must match its player and reference season' USING ERRCODE = '23514';
        END IF;
    ELSIF NEW.kind = 'daily' THEN
        IF NEW.daily_state_id IS NULL OR NEW.annual_card_id IS NOT NULL OR NOT EXISTS (
            SELECT 1 FROM ml.player_season_daily_states state WHERE state.state_id = NEW.daily_state_id
              AND state.player_id = NEW.player_id AND state.season_end_year = NEW.season_end_year
              AND (NEW.source_date IS NULL OR NEW.source_date < state.as_of_date_exclusive)
        ) THEN
            RAISE EXCEPTION 'Daily curve owner must match its player, season and historical prefix' USING ERRCODE = '23514';
        END IF;
    ELSE
        RAISE EXCEPTION 'Unknown player curve kind' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE TRIGGER card_profiles_immutable BEFORE UPDATE OR DELETE ON ml.card_calculation_profiles
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_immutable_change();
CREATE TRIGGER card_snapshots_lifecycle BEFORE INSERT OR UPDATE OR DELETE ON ml.card_input_snapshots
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_snapshot_guard();
CREATE TRIGGER card_input_rows_insert BEFORE INSERT ON ml.card_input_rows
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_input_row_guard();
CREATE TRIGGER card_input_rows_immutable BEFORE UPDATE OR DELETE ON ml.card_input_rows
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_immutable_change();
CREATE TRIGGER card_annual_insert BEFORE INSERT ON ml.player_season_cards
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_result_guard();
CREATE TRIGGER card_annual_immutable BEFORE UPDATE OR DELETE ON ml.player_season_cards
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_immutable_change();
CREATE TRIGGER card_daily_insert BEFORE INSERT ON ml.player_season_daily_states
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_result_guard();
CREATE TRIGGER card_daily_immutable BEFORE UPDATE OR DELETE ON ml.player_season_daily_states
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_immutable_change();
CREATE TRIGGER card_publications_lifecycle BEFORE INSERT OR UPDATE OR DELETE ON ml.card_publications
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_publication_guard();
CREATE TRIGGER card_publication_items_insert BEFORE INSERT ON ml.card_publication_items
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_publication_item_guard();
CREATE TRIGGER card_publication_items_immutable BEFORE UPDATE OR DELETE ON ml.card_publication_items
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_immutable_change();
CREATE TRIGGER card_heads_lifecycle BEFORE INSERT OR UPDATE OR DELETE ON ml.card_publication_heads
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_head_guard();
CREATE TRIGGER card_curves_insert BEFORE INSERT ON ml.player_profile_curve_points
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_curve_guard();
CREATE TRIGGER card_curves_immutable BEFORE UPDATE OR DELETE ON ml.player_profile_curve_points
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_immutable_change();
""";

    public const string RemoveSql = """
DROP FUNCTION IF EXISTS ml.card_storage_curve_guard() CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_head_guard() CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_publication_item_guard() CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_publication_guard() CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_assert_manifest_item(ml.card_publications, bigint, bigint, bigint) CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_result_guard() CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_input_row_guard() CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_snapshot_guard() CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_immutable_change() CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_same_ids(bigint[], bigint[]) CASCADE;
DROP FUNCTION IF EXISTS ml.card_storage_ids_valid(bigint[], boolean) CASCADE;
""";
}

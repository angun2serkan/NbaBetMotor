namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Additive guards for explicit whole-game review exclusions and complete frozen roster input.</summary>
public static class PlayerCardReviewExclusionGuards
{
    public const string InstallSql = """
CREATE OR REPLACE FUNCTION ml.card_review_exclusion_snapshot_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    exclusion jsonb;
    player_value jsonb;
    review_value jsonb;
    excluded_game_ids bigint[] := ARRAY[]::bigint[];
    excluded_player_ids bigint[];
    excluded_review_ids bigint[];
    canonical_ids bigint[];
    excluded_game_id bigint;
    excluded_review_id bigint;
    excluded_review_version integer;
BEGIN
    IF TG_OP = 'UPDATE' AND NOT (OLD.status = 'capturing' AND NEW.status = 'ready') THEN
        -- Existing lifecycle guards reject every other update and freeze the new fields as well.
        RETURN NEW;
    END IF;
    IF NEW.review_policy IS NULL OR NEW.review_policy NOT IN ('block', 'exclude_pending_reviews_v1')
       OR (NEW.review_policy = 'exclude_pending_reviews_v1' AND NEW.kind <> 'annual')
       OR jsonb_typeof(NEW.excluded_games_json) IS DISTINCT FROM 'array' THEN
        RAISE EXCEPTION 'Invalid card snapshot review policy or exclusion array' USING ERRCODE = '23514';
    END IF;
    IF NEW.review_policy = 'block' AND NEW.excluded_games_json <> '[]'::jsonb THEN
        RAISE EXCEPTION 'Block-policy snapshots cannot contain game exclusions' USING ERRCODE = '23514';
    END IF;

    FOR exclusion IN SELECT value FROM jsonb_array_elements(NEW.excluded_games_json) AS item(value)
    LOOP
        IF jsonb_typeof(exclusion) IS DISTINCT FROM 'object'
           OR jsonb_typeof(exclusion -> 'gameId') IS DISTINCT FROM 'number'
           OR COALESCE(exclusion ->> 'gameId', '') !~ '^[1-9][0-9]{0,18}$'
           OR exclusion -> 'reason' IS DISTINCT FROM '"pending_data_review"'::jsonb
           OR jsonb_typeof(exclusion -> 'playerIds') IS DISTINCT FROM 'array'
           OR jsonb_typeof(exclusion -> 'reviews') IS DISTINCT FROM 'array' THEN
            RAISE EXCEPTION 'Malformed card game exclusion' USING ERRCODE = '23514';
        END IF;
        IF (exclusion ->> 'gameId')::numeric > 9223372036854775807 THEN
            RAISE EXCEPTION 'Excluded game identity exceeds bigint range' USING ERRCODE = '23514';
        END IF;
        excluded_game_id := (exclusion ->> 'gameId')::bigint;
        IF excluded_game_id = ANY(excluded_game_ids)
           OR NOT COALESCE(excluded_game_id = ANY(NEW.game_ids), false) THEN
            RAISE EXCEPTION 'Excluded games must be unique members of the full game universe' USING ERRCODE = '23514';
        END IF;
        excluded_game_ids := array_append(excluded_game_ids, excluded_game_id);

        excluded_player_ids := ARRAY[]::bigint[];
        FOR player_value IN SELECT value FROM jsonb_array_elements(exclusion -> 'playerIds') AS item(value)
        LOOP
            IF jsonb_typeof(player_value) IS DISTINCT FROM 'number'
               OR COALESCE(player_value #>> '{}', '') !~ '^[1-9][0-9]{0,18}$' THEN
                RAISE EXCEPTION 'Malformed excluded-game roster identity' USING ERRCODE = '23514';
            END IF;
            IF (player_value #>> '{}')::numeric > 9223372036854775807 THEN
                RAISE EXCEPTION 'Excluded roster identity exceeds bigint range' USING ERRCODE = '23514';
            END IF;
            excluded_player_ids := array_append(excluded_player_ids, (player_value #>> '{}')::bigint);
        END LOOP;
        SELECT COALESCE(array_agg(gp.player_id ORDER BY gp.player_id), ARRAY[]::bigint[])
        INTO canonical_ids FROM nba.game_players gp WHERE gp.game_id = excluded_game_id;
        IF NOT ml.card_storage_ids_valid(excluded_player_ids, true)
           OR NOT ml.card_storage_same_ids(excluded_player_ids, canonical_ids) THEN
            RAISE EXCEPTION 'Exclusion roster must preserve every canonical player in the game' USING ERRCODE = '23514';
        END IF;

        excluded_review_ids := ARRAY[]::bigint[];
        FOR review_value IN SELECT value FROM jsonb_array_elements(exclusion -> 'reviews') AS item(value)
        LOOP
            IF jsonb_typeof(review_value) IS DISTINCT FROM 'object'
               OR jsonb_typeof(review_value -> 'reviewId') IS DISTINCT FROM 'number'
               OR COALESCE(review_value ->> 'reviewId', '') !~ '^[1-9][0-9]{0,18}$'
               OR jsonb_typeof(review_value -> 'version') IS DISTINCT FROM 'number'
               OR COALESCE(review_value ->> 'version', '') !~ '^[1-9][0-9]{0,9}$'
               OR jsonb_typeof(review_value -> 'status') IS DISTINCT FROM 'string'
               OR review_value ->> 'status' = 'approved'
               OR jsonb_typeof(review_value -> 'keepsApprovedData') IS DISTINCT FROM 'boolean'
               OR jsonb_typeof(review_value -> 'sourceFingerprint') IS DISTINCT FROM 'string' THEN
                RAISE EXCEPTION 'Malformed excluded-game review evidence' USING ERRCODE = '23514';
            END IF;
            IF (review_value ->> 'reviewId')::numeric > 9223372036854775807
               OR (review_value ->> 'version')::numeric > 2147483647 THEN
                RAISE EXCEPTION 'Excluded review identity or version exceeds its typed range' USING ERRCODE = '23514';
            END IF;
            excluded_review_id := (review_value ->> 'reviewId')::bigint;
            excluded_review_version := (review_value ->> 'version')::integer;
            IF NOT EXISTS (
                SELECT 1 FROM nba.data_review_cases review
                WHERE review.review_id = excluded_review_id AND review.game_id = excluded_game_id
                  AND review.is_current AND review.status <> 'approved'
                  AND review.version = excluded_review_version
                  AND review.status = review_value ->> 'status'
                  AND to_jsonb(review.keeps_approved_data) = review_value -> 'keepsApprovedData'
                  AND review.source_fingerprint = review_value ->> 'sourceFingerprint'
            ) THEN
                RAISE EXCEPTION 'Game exclusion must match the current nonapproved review evidence' USING ERRCODE = '23514';
            END IF;
            excluded_review_ids := array_append(excluded_review_ids, excluded_review_id);
        END LOOP;
        SELECT COALESCE(array_agg(review.review_id ORDER BY review.review_id), ARRAY[]::bigint[])
        INTO canonical_ids FROM nba.data_review_cases review
        WHERE review.game_id = excluded_game_id AND review.is_current AND review.status <> 'approved';
        IF NOT ml.card_storage_ids_valid(excluded_review_ids, false)
           OR NOT ml.card_storage_same_ids(excluded_review_ids, canonical_ids) THEN
            RAISE EXCEPTION 'Exclusion must contain each current nonapproved review exactly once' USING ERRCODE = '23514';
        END IF;
    END LOOP;

    IF NEW.review_policy = 'exclude_pending_reviews_v1' THEN
        SELECT COALESCE(array_agg(DISTINCT review.game_id ORDER BY review.game_id), ARRAY[]::bigint[])
        INTO canonical_ids FROM nba.data_review_cases review
        WHERE review.game_id = ANY(NEW.game_ids) AND review.is_current AND review.status <> 'approved';
        IF NOT ml.card_storage_same_ids(excluded_game_ids, canonical_ids) THEN
            RAISE EXCEPTION 'Exclusion policy must cover all current nonapproved-review games' USING ERRCODE = '23514';
        END IF;
    END IF;

    IF TG_OP = 'UPDATE' THEN
        IF EXISTS (SELECT 1 FROM ml.card_input_rows input_row
                   WHERE input_row.snapshot_id = NEW.snapshot_id
                     AND input_row.game_id = ANY(excluded_game_ids)) THEN
            RAISE EXCEPTION 'Excluded games cannot contribute frozen input observations' USING ERRCODE = '23514';
        END IF;
        IF EXISTS (
            SELECT gp.game_id, gp.player_id FROM nba.game_players gp
            WHERE gp.game_id = ANY(NEW.game_ids) AND gp.player_id = ANY(NEW.player_ids)
              AND NOT (gp.game_id = ANY(excluded_game_ids))
            EXCEPT
            SELECT input_row.game_id, input_row.player_id FROM ml.card_input_rows input_row
            WHERE input_row.snapshot_id = NEW.snapshot_id
        ) OR EXISTS (
            SELECT input_row.game_id, input_row.player_id FROM ml.card_input_rows input_row
            WHERE input_row.snapshot_id = NEW.snapshot_id
            EXCEPT
            SELECT gp.game_id, gp.player_id FROM nba.game_players gp
            WHERE gp.game_id = ANY(NEW.game_ids) AND gp.player_id = ANY(NEW.player_ids)
              AND NOT (gp.game_id = ANY(excluded_game_ids))
        ) THEN
            RAISE EXCEPTION 'Snapshot input rows must equal the complete selected canonical roster after exclusions' USING ERRCODE = '23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE OR REPLACE FUNCTION ml.card_review_exclusion_input_row_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE
    parent ml.card_input_snapshots%ROWTYPE;
BEGIN
    -- Use the same parent lock as the original row guard to serialize insertion against sealing.
    SELECT * INTO parent FROM ml.card_input_snapshots WHERE snapshot_id = NEW.snapshot_id FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Frozen input row requires its capturing parent snapshot' USING ERRCODE = '23514';
    END IF;
    IF EXISTS (SELECT 1 FROM jsonb_array_elements(parent.excluded_games_json) AS item(exclusion)
               WHERE exclusion -> 'gameId' = to_jsonb(NEW.game_id)) THEN
        RAISE EXCEPTION 'A review-excluded game cannot contribute any input row' USING ERRCODE = '23514';
    END IF;
    RETURN NEW;
END;
$guard$;

CREATE TRIGGER card_review_exclusions_snapshot BEFORE INSERT OR UPDATE ON ml.card_input_snapshots
    FOR EACH ROW EXECUTE FUNCTION ml.card_review_exclusion_snapshot_guard();
CREATE TRIGGER card_review_exclusions_input_row BEFORE INSERT ON ml.card_input_rows
    FOR EACH ROW EXECUTE FUNCTION ml.card_review_exclusion_input_row_guard();
""";

    public const string RemoveSql = """
DROP TRIGGER IF EXISTS card_review_exclusions_input_row ON ml.card_input_rows;
DROP TRIGGER IF EXISTS card_review_exclusions_snapshot ON ml.card_input_snapshots;
DROP FUNCTION IF EXISTS ml.card_review_exclusion_input_row_guard();
DROP FUNCTION IF EXISTS ml.card_review_exclusion_snapshot_guard();
""";
}

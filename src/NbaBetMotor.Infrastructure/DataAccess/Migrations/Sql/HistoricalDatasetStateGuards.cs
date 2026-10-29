namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Shape, temporal lineage and sealed lifecycle checks; numeric calculation stays in Application.</summary>
public static class HistoricalDatasetStateGuards
{
    public const string InstallSql = """
CREATE FUNCTION ml.historical_lock_writable_day(dataset bigint, cutoff date)
RETURNS void LANGUAGE plpgsql AS $guard$
DECLARE parent_status text; day_status text;
BEGIN
    -- Every child write and day seal takes this same dataset lock. No long-lived worker transaction is needed.
    SELECT status INTO parent_status FROM ml.historical_player_datasets WHERE dataset_id=dataset FOR UPDATE;
    SELECT status INTO day_status FROM ml.historical_dataset_days WHERE dataset_id=dataset AND as_of_date_exclusive=cutoff;
    IF parent_status IS DISTINCT FROM 'building' OR day_status IS DISTINCT FROM 'building' THEN
        RAISE EXCEPTION 'Historical writes require a building dataset and day' USING ERRCODE='23514';
    END IF;
END;
$guard$;

CREATE FUNCTION ml.historical_day_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE parent ml.historical_player_datasets%ROWTYPE; expected_count bigint; actual_count bigint;
BEGIN
    IF TG_OP='DELETE' THEN
        RAISE EXCEPTION 'Historical day audit cannot be deleted' USING ERRCODE='23514';
    END IF;
    IF TG_OP='UPDATE' AND (NEW.dataset_id,NEW.as_of_date_exclusive) IS DISTINCT FROM (OLD.dataset_id,OLD.as_of_date_exclusive) THEN
        RAISE EXCEPTION 'Historical day identity is immutable' USING ERRCODE='23514';
    END IF;
    SELECT * INTO parent FROM ml.historical_player_datasets WHERE dataset_id=NEW.dataset_id FOR UPDATE;
    IF NOT FOUND OR parent.status<>'building' OR NEW.as_of_date_exclusive NOT BETWEEN parent.from_date AND parent.to_date
       OR NOT EXISTS(SELECT 1 FROM ml.historical_card_source_games g WHERE g.source_id=parent.source_id AND g.game_date=NEW.as_of_date_exclusive) THEN
        RAISE EXCEPTION 'Historical day is outside its building dataset calendar' USING ERRCODE='23514';
    END IF;
    SELECT count(*) INTO expected_count FROM ml.historical_expected_players(parent.source_id,parent.reference_publication_id,NEW.as_of_date_exclusive);
    IF NEW.expected_player_count<>expected_count THEN
        RAISE EXCEPTION 'Historical day must declare its exact prefix player universe' USING ERRCODE='23514';
    END IF;
    IF TG_OP='INSERT' THEN
        IF NEW.status NOT IN ('pending','building') OR NEW.ready_at IS NOT NULL THEN
            RAISE EXCEPTION 'A historical day starts unsealed' USING ERRCODE='23514';
        END IF;
    ELSE
        IF OLD.status='ready' OR (to_jsonb(NEW)-ARRAY['status','ready_at','error_code','message']) IS DISTINCT FROM
                (to_jsonb(OLD)-ARRAY['status','ready_at','error_code','message'])
           OR NOT ((OLD.status='pending' AND NEW.status IN ('pending','building','failed'))
                OR (OLD.status='building' AND NEW.status IN ('building','ready','failed'))
                OR (OLD.status='failed' AND NEW.status IN ('failed','building'))) THEN
            RAISE EXCEPTION 'Historical day identity and sealed results are immutable' USING ERRCODE='23514';
        END IF;
    END IF;
    IF NEW.status='ready' THEN
        SELECT count(*) INTO actual_count FROM ml.historical_player_days p WHERE p.dataset_id=NEW.dataset_id AND p.as_of_date_exclusive=NEW.as_of_date_exclusive;
        IF actual_count<>expected_count OR EXISTS (
            SELECT 1 FROM ml.historical_player_days p WHERE p.dataset_id=NEW.dataset_id AND p.as_of_date_exclusive=NEW.as_of_date_exclusive
                AND ((SELECT count(*) FROM ml.historical_player_windows w WHERE w.player_day_id=p.player_day_id)<>4
                  OR (SELECT count(*) FROM ml.historical_player_window_halves h WHERE h.player_day_id=p.player_day_id)<>8
                  OR NOT EXISTS(SELECT 1 FROM ml.historical_player_windows w WHERE w.player_day_id=p.player_day_id AND w.window_size=0 AND w.games_observed=p.included_player_games)
                  OR NOT EXISTS(SELECT 1 FROM ml.historical_player_windows w WHERE w.player_day_id=p.player_day_id AND w.window_size=0
                      AND p.days_since_last_observation IS NOT DISTINCT FROM NEW.as_of_date_exclusive-w.latest_observed_date
                      AND p.days_since_last_participation IS NOT DISTINCT FROM NEW.as_of_date_exclusive-w.latest_played_date
                      AND p.status=CASE WHEN p.included_player_games=0 AND p.excluded_player_games>0 THEN 'no_usable_history'
                          WHEN p.included_player_games=0 THEN 'empty_current_season' WHEN w.games_played=0 THEN 'no_played_games' ELSE 'ready' END))
        ) THEN
            RAISE EXCEPTION 'Historical day requires every player, four windows and both halves before sealing' USING ERRCODE='23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER historical_day_guard BEFORE INSERT OR UPDATE OR DELETE ON ml.historical_dataset_days
FOR EACH ROW EXECUTE FUNCTION ml.historical_day_guard();

CREATE FUNCTION ml.historical_player_day_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE parent ml.historical_player_datasets%ROWTYPE; annual_id bigint; included_count integer; excluded_count integer; any_excluded boolean;
BEGIN
    IF TG_OP='DELETE' THEN
        RAISE EXCEPTION 'Historical player day audit cannot be deleted' USING ERRCODE='23514';
    END IF;
    IF TG_OP='UPDATE' AND (NEW.player_day_id,NEW.dataset_id,NEW.as_of_date_exclusive,NEW.player_id) IS DISTINCT FROM
            (OLD.player_day_id,OLD.dataset_id,OLD.as_of_date_exclusive,OLD.player_id) THEN
        RAISE EXCEPTION 'Historical player day identity is immutable' USING ERRCODE='23514';
    END IF;
    PERFORM ml.historical_lock_writable_day(NEW.dataset_id,NEW.as_of_date_exclusive);
    SELECT * INTO parent FROM ml.historical_player_datasets WHERE dataset_id=NEW.dataset_id;
    IF NOT EXISTS(SELECT 1 FROM ml.historical_expected_players(parent.source_id,parent.reference_publication_id,NEW.as_of_date_exclusive) x WHERE x.player_id=NEW.player_id) THEN
        RAISE EXCEPTION 'Player was not known before the historical cutoff' USING ERRCODE='23514';
    END IF;
    SELECT annual_card_id INTO annual_id FROM ml.card_publication_items WHERE publication_id=parent.reference_publication_id AND player_id=NEW.player_id;
    IF NEW.annual_card_id IS DISTINCT FROM annual_id THEN
        RAISE EXCEPTION 'Historical player day must bind the exact pinned previous-season card' USING ERRCODE='23514';
    END IF;
    SELECT count(*) FILTER (WHERE NOT is_excluded),count(*) FILTER (WHERE is_excluded) INTO included_count,excluded_count
        FROM ml.historical_card_source_games WHERE source_id=parent.source_id AND game_date<NEW.as_of_date_exclusive AND NEW.player_id=ANY(roster_player_ids);
    SELECT EXISTS(SELECT 1 FROM ml.historical_card_source_games WHERE source_id=parent.source_id AND game_date<NEW.as_of_date_exclusive AND is_excluded) INTO any_excluded;
    IF NEW.included_player_games<>included_count OR NEW.excluded_player_games<>excluded_count
       OR NEW.coverage_status<>(CASE WHEN included_count=0 AND excluded_count>0 THEN 'all_observed_games_excluded'
            WHEN any_excluded THEN 'review_games_excluded' ELSE 'complete' END) THEN
        RAISE EXCEPTION 'Historical player coverage must match the frozen prefix' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER historical_player_day_guard BEFORE INSERT OR UPDATE OR DELETE ON ml.historical_player_days
FOR EACH ROW EXECUTE FUNCTION ml.historical_player_day_guard();

CREATE FUNCTION ml.historical_window_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE player_day ml.historical_player_days%ROWTYPE; parent ml.historical_player_datasets%ROWTYPE; ids bigint[];
BEGIN
    IF TG_OP='DELETE' THEN
        RAISE EXCEPTION 'Historical window audit cannot be deleted' USING ERRCODE='23514';
    END IF;
    IF TG_OP='UPDATE' AND (NEW.player_day_id,NEW.window_size) IS DISTINCT FROM (OLD.player_day_id,OLD.window_size) THEN
        RAISE EXCEPTION 'Historical window identity is immutable' USING ERRCODE='23514';
    END IF;
    SELECT * INTO player_day FROM ml.historical_player_days WHERE player_day_id=CASE WHEN TG_OP='DELETE' THEN OLD.player_day_id ELSE NEW.player_day_id END;
    PERFORM ml.historical_lock_writable_day(player_day.dataset_id,player_day.as_of_date_exclusive);
    SELECT * INTO parent FROM ml.historical_player_datasets WHERE dataset_id=player_day.dataset_id;
    IF NEW.latest_observed_date>=player_day.as_of_date_exclusive OR NEW.latest_played_date>=player_day.as_of_date_exclusive
       OR NEW.first_observed_date<make_date(parent.season_end_year-1,10,1)
       OR NEW.latest_played_date<make_date(parent.season_end_year-1,10,1) THEN
        RAISE EXCEPTION 'Historical window dates must precede the target game day' USING ERRCODE='23514';
    END IF;
    IF NEW.window_size=0 THEN
        IF NEW.games_observed<>player_day.included_player_games THEN
            RAISE EXCEPTION 'Season window count must match the complete included prefix' USING ERRCODE='23514';
        END IF;
    ELSE
        ids=COALESCE(NEW.played_game_ids,'{}'::bigint[])||COALESCE(NEW.roster_game_ids,'{}'::bigint[]);
        IF EXISTS(SELECT 1 FROM unnest(ids) x(id) WHERE NOT EXISTS(
            SELECT 1 FROM ml.historical_card_source_games g WHERE g.source_id=parent.source_id AND g.game_id=x.id
                AND NOT g.is_excluded AND g.game_date<player_day.as_of_date_exclusive AND player_day.player_id=ANY(g.roster_player_ids))) THEN
            RAISE EXCEPTION 'Window membership must use this player frozen nonexcluded past games' USING ERRCODE='23514';
        END IF;
        IF NEW.games_observed<>LEAST(NEW.window_size,player_day.included_player_games) THEN
            RAISE EXCEPTION 'Roster window count must use the last bounded prefix' USING ERRCODE='23514';
        END IF;
        IF EXISTS(SELECT 1 FROM unnest(NEW.played_game_ids) x(id) WHERE NOT EXISTS(
            SELECT 1 FROM ml.card_input_rows r JOIN ml.historical_card_sources s ON s.snapshot_id=r.snapshot_id
            WHERE s.source_id=parent.source_id AND r.game_id=x.id AND r.player_id=player_day.player_id
                AND r.input_json->>'participation'='0')) THEN
            RAISE EXCEPTION 'Played window membership must use confirmed played observations' USING ERRCODE='23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER historical_window_guard BEFORE INSERT OR UPDATE OR DELETE ON ml.historical_player_windows
FOR EACH ROW EXECUTE FUNCTION ml.historical_window_guard();

CREATE FUNCTION ml.historical_window_half_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE player_day ml.historical_player_days%ROWTYPE;
BEGIN
    IF TG_OP='DELETE' THEN
        RAISE EXCEPTION 'Historical half audit cannot be deleted' USING ERRCODE='23514';
    END IF;
    IF TG_OP='UPDATE' AND (NEW.player_day_id,NEW.window_size,NEW.scope) IS DISTINCT FROM (OLD.player_day_id,OLD.window_size,OLD.scope) THEN
        RAISE EXCEPTION 'Historical half identity is immutable' USING ERRCODE='23514';
    END IF;
    SELECT * INTO player_day FROM ml.historical_player_days WHERE player_day_id=CASE WHEN TG_OP='DELETE' THEN OLD.player_day_id ELSE NEW.player_day_id END;
    PERFORM ml.historical_lock_writable_day(player_day.dataset_id,player_day.as_of_date_exclusive);
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER historical_window_half_guard BEFORE INSERT OR UPDATE OR DELETE ON ml.historical_player_window_halves
FOR EACH ROW EXECUTE FUNCTION ml.historical_window_half_guard();

CREATE FUNCTION ml.historical_job_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE parent ml.historical_dataset_jobs%ROWTYPE; dataset ml.historical_player_datasets%ROWTYPE;
BEGIN
    IF TG_OP='DELETE' THEN
        RAISE EXCEPTION 'Historical preparation job audit cannot be deleted' USING ERRCODE='23514';
    END IF;
    IF NOT EXISTS(SELECT 1 FROM ml.card_publications p WHERE p.publication_id=NEW.reference_publication_id AND p.kind='annual'
        AND p.status='published' AND p.publication_scope='full' AND p.season_end_year=NEW.season_end_year-1)
        OR NOT EXISTS(SELECT 1 FROM ml.card_calculation_profiles p WHERE p.profile_id=NEW.profile_id AND p.kind='daily') THEN
        RAISE EXCEPTION 'Historical request requires the full previous annual and a daily profile' USING ERRCODE='23514';
    END IF;
    IF TG_OP='INSERT' THEN
        IF NEW.status<>'queued' OR NEW.last_completed_date IS NOT NULL OR NEW.completed_at IS NOT NULL THEN
            RAISE EXCEPTION 'Historical request must start queued without progress' USING ERRCODE='23514';
        END IF;
        IF NEW.parent_job_id IS NOT NULL THEN
            SELECT * INTO parent FROM ml.historical_dataset_jobs WHERE job_id=NEW.parent_job_id;
            IF NOT FOUND OR parent.status IN ('queued','capturing','running','cancel_requested','succeeded')
                OR (NEW.season_end_year,NEW.from_date,NEW.to_date,NEW.reference_publication_id,NEW.profile_id) IS DISTINCT FROM
                   (parent.season_end_year,parent.from_date,parent.to_date,parent.reference_publication_id,parent.profile_id)
                OR (parent.source_id IS NOT NULL AND NEW.source_id IS DISTINCT FROM parent.source_id)
                OR (parent.dataset_id IS NOT NULL AND NEW.dataset_id IS DISTINCT FROM parent.dataset_id) THEN
                RAISE EXCEPTION 'Historical retry must inherit the stopped frozen request' USING ERRCODE='23514';
            END IF;
        END IF;
    ELSE
        IF OLD.status NOT IN ('queued','capturing','running','cancel_requested')
            OR (to_jsonb(NEW)-ARRAY['status','source_id','dataset_id','started_at','completed_at','last_completed_date','error_code','message']) IS DISTINCT FROM
               (to_jsonb(OLD)-ARRAY['status','source_id','dataset_id','started_at','completed_at','last_completed_date','error_code','message'])
            OR (OLD.source_id IS NOT NULL AND NEW.source_id IS DISTINCT FROM OLD.source_id)
            OR (OLD.dataset_id IS NOT NULL AND NEW.dataset_id IS DISTINCT FROM OLD.dataset_id)
            OR (OLD.last_completed_date IS NOT NULL AND (NEW.last_completed_date IS NULL OR NEW.last_completed_date<OLD.last_completed_date)) THEN
            RAISE EXCEPTION 'Historical terminal jobs and frozen request identities are immutable' USING ERRCODE='23514';
        END IF;
    END IF;
    IF NEW.source_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM ml.historical_card_sources s
        WHERE s.source_id=NEW.source_id AND s.status='ready' AND s.season_end_year=NEW.season_end_year) THEN
        RAISE EXCEPTION 'Historical request source must be sealed in the target season' USING ERRCODE='23514';
    END IF;
    IF NEW.dataset_id IS NOT NULL THEN
        SELECT * INTO dataset FROM ml.historical_player_datasets WHERE dataset_id=NEW.dataset_id;
        IF NOT FOUND OR (NEW.source_id,NEW.season_end_year,NEW.reference_publication_id,NEW.profile_id,NEW.from_date,NEW.to_date) IS DISTINCT FROM
            (dataset.source_id,dataset.season_end_year,dataset.reference_publication_id,dataset.profile_id,dataset.from_date,dataset.to_date)
            OR (NEW.status='succeeded' AND dataset.status<>'published') THEN
            RAISE EXCEPTION 'Historical request must bind its exact dataset envelope' USING ERRCODE='23514';
        END IF;
    END IF;
    IF NEW.last_completed_date IS NOT NULL AND (NEW.dataset_id IS NULL OR NOT EXISTS(
        SELECT 1 FROM ml.historical_dataset_days d WHERE d.dataset_id=NEW.dataset_id AND d.as_of_date_exclusive=NEW.last_completed_date AND d.status='ready')) THEN
        RAISE EXCEPTION 'Historical checkpoint must refer to a sealed day' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER historical_job_guard BEFORE INSERT OR UPDATE OR DELETE ON ml.historical_dataset_jobs
FOR EACH ROW EXECUTE FUNCTION ml.historical_job_guard();
CREATE UNIQUE INDEX historical_dataset_jobs_one_active ON ml.historical_dataset_jobs ((true))
    WHERE status IN ('queued','capturing','running','cancel_requested');
""";

    public const string RemoveSql = """
DROP TRIGGER historical_job_guard ON ml.historical_dataset_jobs;
DROP TRIGGER historical_window_half_guard ON ml.historical_player_window_halves;
DROP TRIGGER historical_window_guard ON ml.historical_player_windows;
DROP TRIGGER historical_player_day_guard ON ml.historical_player_days;
DROP TRIGGER historical_day_guard ON ml.historical_dataset_days;
DROP FUNCTION ml.historical_job_guard();
DROP FUNCTION ml.historical_window_half_guard();
DROP FUNCTION ml.historical_window_guard();
DROP FUNCTION ml.historical_player_day_guard();
DROP FUNCTION ml.historical_day_guard();
DROP FUNCTION ml.historical_lock_writable_day(bigint,date);
""";
}

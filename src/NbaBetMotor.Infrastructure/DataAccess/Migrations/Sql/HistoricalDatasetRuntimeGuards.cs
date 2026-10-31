namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Runtime ownership precedes existing shape guards; completed results remain immutable.</summary>
public static class HistoricalDatasetRuntimeGuards
{
    public const string InstallSql = """
CREATE FUNCTION ml.historical_contiguous_checkpoint(dataset bigint)
RETURNS date LANGUAGE sql STABLE AS $guard$
    WITH expected AS (
        SELECT DISTINCT g.game_date AS day
        FROM ml.historical_player_datasets d
        JOIN ml.historical_card_source_games g ON g.source_id=d.source_id
        WHERE d.dataset_id=dataset AND g.game_date BETWEEN d.from_date AND d.to_date
    ), first_missing AS (
        SELECT min(e.day) AS day FROM expected e
        WHERE NOT EXISTS(SELECT 1 FROM ml.historical_dataset_days d
            WHERE d.dataset_id=dataset AND d.as_of_date_exclusive=e.day AND d.status='ready')
    )
    SELECT max(e.day) FROM expected e CROSS JOIN first_missing f
    WHERE f.day IS NULL OR e.day<f.day;
$guard$;

CREATE FUNCTION ml.historical_assert_runtime_owner(dataset bigint)
RETURNS void LANGUAGE plpgsql AS $guard$
DECLARE setting text; owner_id bigint; owner ml.historical_dataset_jobs%ROWTYPE;
BEGIN
    setting := current_setting('nbm.historical_job_id', true);
    IF NULLIF(setting,'') IS NULL THEN
        IF EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE dataset_id=dataset) THEN
            RAISE EXCEPTION 'A job-bound dataset requires an owning historical job' USING ERRCODE='23514';
        END IF;
        RETURN;
    END IF;
    IF setting !~ '^[1-9][0-9]{0,18}$' THEN
        RAISE EXCEPTION 'Invalid historical execution owner' USING ERRCODE='23514';
    END IF;
    owner_id := setting::bigint;
    SELECT * INTO owner FROM ml.historical_dataset_jobs WHERE job_id=owner_id FOR UPDATE;
    IF NOT FOUND OR owner.status<>'running' OR owner.dataset_id IS DISTINCT FROM dataset THEN
        RAISE EXCEPTION 'Historical execution owner is no longer running for this dataset' USING ERRCODE='23514';
    END IF;
END;
$guard$;

CREATE FUNCTION ml.historical_runtime_owner_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE dataset bigint;
BEGIN
    IF TG_TABLE_NAME IN ('historical_dataset_days','historical_player_days') THEN
        dataset := NEW.dataset_id;
    ELSE
        SELECT dataset_id INTO dataset FROM ml.historical_player_days WHERE player_day_id=NEW.player_day_id;
    END IF;
    PERFORM ml.historical_assert_runtime_owner(dataset);
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER aaa_historical_day_runtime_owner BEFORE INSERT OR UPDATE ON ml.historical_dataset_days
FOR EACH ROW EXECUTE FUNCTION ml.historical_runtime_owner_guard();
CREATE TRIGGER aaa_historical_player_runtime_owner BEFORE INSERT OR UPDATE ON ml.historical_player_days
FOR EACH ROW EXECUTE FUNCTION ml.historical_runtime_owner_guard();
CREATE TRIGGER aaa_historical_window_runtime_owner BEFORE INSERT OR UPDATE ON ml.historical_player_windows
FOR EACH ROW EXECUTE FUNCTION ml.historical_runtime_owner_guard();
CREATE TRIGGER aaa_historical_half_runtime_owner BEFORE INSERT OR UPDATE ON ml.historical_player_window_halves
FOR EACH ROW EXECUTE FUNCTION ml.historical_runtime_owner_guard();

CREATE FUNCTION ml.historical_job_runtime_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE parent_status text; dataset ml.historical_player_datasets%ROWTYPE;
    expected_count integer; actual_count integer; checkpoint date; final_date date;
BEGIN
    IF TG_OP='INSERT' AND NEW.parent_job_id IS NOT NULL THEN
        SELECT status INTO parent_status FROM ml.historical_dataset_jobs WHERE job_id=NEW.parent_job_id;
        IF parent_status='prepared' THEN
            RAISE EXCEPTION 'A prepared job does not need calculation retry' USING ERRCODE='23514';
        END IF;
    END IF;
    IF TG_OP='UPDATE' THEN
        IF (OLD.status<>'queued' AND NEW.status='queued')
           OR (OLD.status='cancel_requested' AND NEW.status IN ('capturing','running')) THEN
            RAISE EXCEPTION 'Historical execution permission cannot be revived on the same job' USING ERRCODE='23514';
        END IF;
    END IF;
    IF NEW.last_completed_date IS NOT NULL THEN
        checkpoint := ml.historical_contiguous_checkpoint(NEW.dataset_id);
        IF NEW.last_completed_date IS DISTINCT FROM checkpoint THEN
            RAISE EXCEPTION 'Historical checkpoint must be the complete contiguous ready prefix' USING ERRCODE='23514';
        END IF;
    END IF;
    IF NEW.status='prepared' THEN
        SELECT * INTO dataset FROM ml.historical_player_datasets WHERE dataset_id=NEW.dataset_id;
        IF NOT FOUND OR dataset.status<>'building' THEN
            RAISE EXCEPTION 'Prepared calculation requires an unpublished building dataset' USING ERRCODE='23514';
        END IF;
        SELECT count(*),max(game_date) INTO expected_count,final_date FROM (
            SELECT DISTINCT game_date FROM ml.historical_card_source_games
            WHERE source_id=dataset.source_id AND game_date BETWEEN dataset.from_date AND dataset.to_date
        ) dates;
        SELECT count(*) INTO actual_count FROM ml.historical_dataset_days WHERE dataset_id=NEW.dataset_id;
        IF expected_count=0 OR expected_count<>dataset.expected_day_count OR actual_count<>expected_count
            OR NEW.last_completed_date IS DISTINCT FROM final_date
            OR EXISTS(SELECT 1 FROM ml.historical_dataset_days WHERE dataset_id=NEW.dataset_id AND status<>'ready')
            OR (SELECT count(*) FROM ml.historical_player_days WHERE dataset_id=NEW.dataset_id)<>dataset.expected_player_day_count THEN
            RAISE EXCEPTION 'Prepared calculation requires all expected complete days and players' USING ERRCODE='23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER aaa_historical_job_runtime BEFORE INSERT OR UPDATE ON ml.historical_dataset_jobs
FOR EACH ROW EXECUTE FUNCTION ml.historical_job_runtime_guard();
""";

    public const string RemoveSql = """
DROP TRIGGER aaa_historical_job_runtime ON ml.historical_dataset_jobs;
DROP TRIGGER aaa_historical_half_runtime_owner ON ml.historical_player_window_halves;
DROP TRIGGER aaa_historical_window_runtime_owner ON ml.historical_player_windows;
DROP TRIGGER aaa_historical_player_runtime_owner ON ml.historical_player_days;
DROP TRIGGER aaa_historical_day_runtime_owner ON ml.historical_dataset_days;
DROP FUNCTION ml.historical_job_runtime_guard();
DROP FUNCTION ml.historical_runtime_owner_guard();
DROP FUNCTION ml.historical_assert_runtime_owner(bigint);
DROP FUNCTION ml.historical_contiguous_checkpoint(bigint);
""";
}

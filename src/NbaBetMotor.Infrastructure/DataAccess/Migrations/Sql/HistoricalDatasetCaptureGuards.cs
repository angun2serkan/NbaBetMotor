namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Capture intent is immutable, retry-inherited and bound only by its current owning execution.</summary>
public static class HistoricalDatasetCaptureGuards
{
    public const string InstallSql = """
CREATE FUNCTION ml.historical_job_capture_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE parent ml.historical_dataset_jobs%ROWTYPE;
BEGIN
    IF TG_OP='UPDATE' AND (NEW.source_selection_mode,NEW.expected_source_hash) IS DISTINCT FROM
        (OLD.source_selection_mode,OLD.expected_source_hash) THEN
        RAISE EXCEPTION 'Historical source capture selection is immutable' USING ERRCODE='23514';
    END IF;
    IF TG_OP='INSERT' AND NEW.parent_job_id IS NOT NULL THEN
        SELECT * INTO parent FROM ml.historical_dataset_jobs WHERE job_id=NEW.parent_job_id;
        IF NOT FOUND OR (NEW.source_selection_mode,NEW.expected_source_hash) IS DISTINCT FROM
            (parent.source_selection_mode,parent.expected_source_hash) THEN
            RAISE EXCEPTION 'Historical retry must inherit the exact source capture selection' USING ERRCODE='23514';
        END IF;
    END IF;
    IF NEW.source_selection_mode='capture_expected' THEN
        IF NEW.source_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM ml.historical_card_sources s
            WHERE s.source_id=NEW.source_id AND s.status='ready' AND s.source_hash=NEW.expected_source_hash
                AND s.season_end_year=NEW.season_end_year) THEN
            RAISE EXCEPTION 'Historical capture must bind its exact sealed source hash' USING ERRCODE='23514';
        END IF;
        IF TG_OP='UPDATE' AND OLD.source_id IS NULL AND NEW.source_id IS NOT NULL THEN
            IF OLD.status<>'capturing' OR NEW.status<>'running' OR NEW.dataset_id IS NULL
                OR current_setting('nbm.historical_capture_job_id',true) IS DISTINCT FROM NEW.job_id::text THEN
                RAISE EXCEPTION 'Historical capture binding requires its current capturing owner' USING ERRCODE='23514';
            END IF;
        END IF;
    END IF;
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER aaa_historical_capture_job BEFORE INSERT OR UPDATE ON ml.historical_dataset_jobs
FOR EACH ROW EXECUTE FUNCTION ml.historical_job_capture_guard();
""";

    public const string RemoveSql = """
DROP TRIGGER aaa_historical_capture_job ON ml.historical_dataset_jobs;
DROP FUNCTION ml.historical_job_capture_guard();
""";

    public const string RefuseAuditDowngradeSql = """
DO $guard$ BEGIN
    IF EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE source_selection_mode='capture_expected') THEN
        RAISE EXCEPTION 'Cannot remove historical source capture intent while request audit exists' USING ERRCODE='23514';
    END IF;
END $guard$;
""";
}

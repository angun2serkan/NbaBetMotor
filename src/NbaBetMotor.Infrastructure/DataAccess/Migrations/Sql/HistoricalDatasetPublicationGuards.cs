namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Job-bound dataset publication and its owning success must commit together.</summary>
public static class HistoricalDatasetPublicationGuards
{
    public const string InstallSql = """
CREATE OR REPLACE FUNCTION ml.historical_job_guard()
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
        IF OLD.status='prepared' AND NEW.status='succeeded' THEN
            IF (to_jsonb(NEW)-'status') IS DISTINCT FROM (to_jsonb(OLD)-'status')
                OR current_setting('nbm.historical_publication_job_id',true) IS DISTINCT FROM NEW.job_id::text THEN
                RAISE EXCEPTION 'Historical publication may only change its prepared owner status' USING ERRCODE='23514';
            END IF;
        ELSIF NEW.status='succeeded' THEN
            RAISE EXCEPTION 'Historical publication requires the prepared owner transition' USING ERRCODE='23514';
        ELSIF OLD.status NOT IN ('queued','capturing','running','cancel_requested')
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

CREATE FUNCTION ml.historical_publication_owner_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE setting text; owner_id bigint; owner ml.historical_dataset_jobs%ROWTYPE;
BEGIN
    IF NEW.status='published' AND OLD.status<>'published'
        AND EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE dataset_id=NEW.dataset_id) THEN
        setting := current_setting('nbm.historical_publication_job_id',true);
        IF NULLIF(setting,'') IS NULL OR setting !~ '^[1-9][0-9]{0,18}$' THEN
            RAISE EXCEPTION 'Job-bound publication requires a prepared owning request' USING ERRCODE='23514';
        END IF;
        owner_id := setting::bigint;
        SELECT * INTO owner FROM ml.historical_dataset_jobs WHERE job_id=owner_id FOR UPDATE;
        IF NOT FOUND OR owner.status<>'prepared'
            OR (owner.dataset_id,owner.source_id,owner.season_end_year,owner.reference_publication_id,owner.profile_id,owner.from_date,owner.to_date)
                IS DISTINCT FROM (NEW.dataset_id,NEW.source_id,NEW.season_end_year,NEW.reference_publication_id,NEW.profile_id,NEW.from_date,NEW.to_date) THEN
            RAISE EXCEPTION 'Prepared publication owner must match the complete dataset envelope' USING ERRCODE='23514';
        END IF;
    END IF;
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER aaa_historical_dataset_publication_owner BEFORE UPDATE ON ml.historical_player_datasets
FOR EACH ROW EXECUTE FUNCTION ml.historical_publication_owner_guard();

CREATE FUNCTION ml.historical_publication_commit_guard()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE dataset_key bigint; setting text; owner_id bigint; owner ml.historical_dataset_jobs%ROWTYPE;
    dataset ml.historical_player_datasets%ROWTYPE;
BEGIN
    dataset_key := NEW.dataset_id;
    SELECT * INTO dataset FROM ml.historical_player_datasets WHERE dataset_id=dataset_key;
    IF TG_TABLE_NAME='historical_player_datasets'
        AND NOT EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE dataset_id=dataset_key) THEN
        RETURN NULL;
    END IF;
    setting := current_setting('nbm.historical_publication_job_id',true);
    IF NULLIF(setting,'') IS NULL OR setting !~ '^[1-9][0-9]{0,18}$' THEN
        RAISE EXCEPTION 'Published dataset and owning job success require one publication transaction' USING ERRCODE='23514';
    END IF;
    owner_id := setting::bigint;
    SELECT * INTO owner FROM ml.historical_dataset_jobs WHERE job_id=owner_id;
    IF NOT FOUND OR owner.status<>'succeeded' OR dataset.status<>'published'
        OR (owner.dataset_id,owner.source_id,owner.season_end_year,owner.reference_publication_id,owner.profile_id,owner.from_date,owner.to_date)
            IS DISTINCT FROM (dataset.dataset_id,dataset.source_id,dataset.season_end_year,dataset.reference_publication_id,dataset.profile_id,dataset.from_date,dataset.to_date) THEN
        RAISE EXCEPTION 'Historical dataset publication and exact owner success must commit atomically' USING ERRCODE='23514';
    END IF;
    IF TG_TABLE_NAME='historical_dataset_jobs' THEN
        IF owner.job_id<>NEW.job_id THEN
            RAISE EXCEPTION 'Publication owner does not match the succeeded request' USING ERRCODE='23514';
        END IF;
    END IF;
    RETURN NULL;
END;
$guard$;
CREATE CONSTRAINT TRIGGER historical_dataset_publication_commit AFTER UPDATE ON ml.historical_player_datasets
DEFERRABLE INITIALLY DEFERRED FOR EACH ROW
WHEN (NEW.status='published' AND OLD.status<>'published')
EXECUTE FUNCTION ml.historical_publication_commit_guard();
CREATE CONSTRAINT TRIGGER historical_job_publication_commit AFTER UPDATE ON ml.historical_dataset_jobs
DEFERRABLE INITIALLY DEFERRED FOR EACH ROW
WHEN (NEW.status='succeeded' AND OLD.status='prepared')
EXECUTE FUNCTION ml.historical_publication_commit_guard();
CREATE UNIQUE INDEX historical_dataset_jobs_one_publisher ON ml.historical_dataset_jobs(dataset_id) WHERE status='succeeded';
""";

    public const string RemoveSql = """
DROP INDEX ml.historical_dataset_jobs_one_publisher;
DROP TRIGGER historical_job_publication_commit ON ml.historical_dataset_jobs;
DROP TRIGGER historical_dataset_publication_commit ON ml.historical_player_datasets;
DROP TRIGGER aaa_historical_dataset_publication_owner ON ml.historical_player_datasets;
DROP FUNCTION ml.historical_publication_commit_guard();
DROP FUNCTION ml.historical_publication_owner_guard();
""";

    public static string PreviousJobGuardSql
    {
        get
        {
            const string marker = "CREATE FUNCTION ml.historical_job_guard()";
            var sql = HistoricalDatasetStateGuards.InstallSql;
            var start = sql.IndexOf(marker, StringComparison.Ordinal);
            var end = sql.IndexOf("$guard$;", start, StringComparison.Ordinal) + "$guard$;".Length;
            return sql[start..end].Replace(marker, "CREATE OR REPLACE FUNCTION ml.historical_job_guard()", StringComparison.Ordinal);
        }
    }
}

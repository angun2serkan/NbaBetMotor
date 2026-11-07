namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Durable exact-scope cleanup. Every destructive batch commits with its checkpoint.</summary>
public static class HistoricalCleanupJobGuards
{
    public static string InstallSql => SchemaSql + "\n" + FunctionsSql + "\n" + PreviewSql + "\n"
        + DatasetGuardSql + "\n" + JobGuardSql + "\n" + DeleteGuardsSql;

    public const string RefuseDowngradeSql = """
DO $guard$ BEGIN
    IF EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs)
       OR EXISTS(SELECT 1 FROM ml.historical_player_datasets WHERE cleanup_job_id IS NOT NULL) THEN
        RAISE EXCEPTION 'Cannot remove durable cleanup jobs or their permanent evidence' USING ERRCODE='23514';
    END IF;
END $guard$;
""";

    public static string RemoveSql => RefuseDowngradeSql + "\n" + """
DROP INDEX ml.historical_player_days_cleanup_cursor;
DROP TRIGGER historical_cleanup_days_delete ON ml.historical_dataset_days;
DROP TRIGGER historical_cleanup_players_delete ON ml.historical_player_days;
DROP TRIGGER historical_cleanup_windows_delete ON ml.historical_player_windows;
DROP TRIGGER historical_cleanup_halves_delete ON ml.historical_player_window_halves;
DROP TRIGGER historical_cleanup_production_jobs_delete ON ml.historical_dataset_jobs;
DROP FUNCTION ml.historical_cleanup_delete_statement();
DROP FUNCTION ml.historical_cleanup_action(uuid,text);
DROP FUNCTION ml.historical_cleanup_control(uuid,text);
DROP FUNCTION ml.historical_cleanup_list(integer);
DROP FUNCTION ml.historical_cleanup_list(integer,bigint,text,integer);
DROP FUNCTION ml.historical_cleanup_find(text);
DROP FUNCTION ml.historical_cleanup_get(uuid);
DROP FUNCTION ml.historical_cleanup_job_json(uuid);
DROP FUNCTION ml.historical_cleanup_enqueue(bigint,text,text,text);
DROP FUNCTION ml.historical_cleanup_claim(text,integer);
DROP FUNCTION ml.historical_cleanup_batch(uuid,text,bigint,integer,integer);
DROP FUNCTION ml.historical_cleanup_fail(uuid,text,bigint,text,text);
DROP FUNCTION ml.historical_cleanup_counts(bigint,bigint[]);
ALTER TABLE ml.historical_player_datasets DROP CONSTRAINT historical_player_datasets_cleanup_fkey;
DROP TABLE ml.historical_cleanup_jobs;
DROP FUNCTION ml.historical_cleanup_job_integrity();
""" + "\n" + string.Join("\n", new[] { "historical_day_guard", "historical_player_day_guard", "historical_window_guard",
            "historical_window_half_guard", "historical_job_guard", "historical_cleanup_request_deleted", "historical_cleanup_scope_allows",
            "historical_cleanup_preview", "historical_cleanup_delete" }.Select(name => Extract(HistoricalCleanupGuards.InstallSql, name)))
        + "\n" + Extract(HistoricalFullReviewExclusionGuards.InstallSql, "historical_player_dataset_guard");

    private static string Extract(string sql, string name)
    {
        var marker = "FUNCTION ml." + name + "(";
        var point = sql.IndexOf(marker, StringComparison.Ordinal);
        var start = sql.LastIndexOf("CREATE", point, StringComparison.Ordinal);
        var end = sql.IndexOf("$guard$;", point, StringComparison.Ordinal) + "$guard$;".Length;
        if (point < 0 || start < 0 || end < point) throw new InvalidOperationException("Missing cleanup predecessor: " + name);
        return sql[start..end].Replace("CREATE FUNCTION", "CREATE OR REPLACE FUNCTION", StringComparison.Ordinal);
    }

    private static string ReplaceOnce(string sql, string before, string after)
    {
        var index = sql.IndexOf(before, StringComparison.Ordinal);
        if (index < 0 || sql.IndexOf(before, index + before.Length, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException("Cleanup guard replacement must match once: " + before);
        return sql.Replace(before, after, StringComparison.Ordinal);
    }

    private static string PreviewSql => ReplaceOnce(
        Extract(HistoricalCleanupGuards.InstallSql, "historical_cleanup_preview"),
        """
    IF EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE status IN ('queued','capturing','running','cancel_requested','prepared'))
       OR EXISTS(SELECT 1 FROM ml.daily_card_jobs WHERE status IN ('queued','capturing','running','cancel_requested','prepared'))
       OR EXISTS(SELECT 1 FROM ml.annual_card_jobs WHERE status IN ('queued','capturing','running','cancel_requested','prepared')) THEN
        blockers := blockers || jsonb_build_array('Bir oyuncu kartı üretimi devam ediyor. Temizlemeden önce çalışan üretimleri tamamlayın veya durdurun.');
    END IF;
""",
        """
    IF EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs cleanup
        WHERE cleanup.status NOT IN ('succeeded','cancelled')
          AND (cleanup.dataset_id=target.dataset_id OR target.job_id=ANY(cleanup.job_ids))) THEN
        blockers := blockers || jsonb_build_array('Bu kapsam için kalıcı bir temizleme işi zaten var; mevcut işi takip edin.');
    END IF;
""");

    private static string DatasetGuardSql => ReplaceOnce(
        Extract(HistoricalFullReviewExclusionGuards.InstallSql, "historical_player_dataset_guard"),
        "BEGIN\n    IF TG_OP = 'DELETE' THEN",
        """
BEGIN
    IF TG_OP='DELETE' THEN
        IF OLD.status<>'deleting' OR NOT ml.historical_cleanup_scope_allows(OLD.dataset_id,NULL) THEN
            RAISE EXCEPTION 'Deleting dataset requires its exact cleanup finalization' USING ERRCODE='23514';
        END IF;
        RETURN OLD;
    END IF;
    IF TG_OP='UPDATE' AND (OLD.status='deleting' OR NEW.status='deleting'
        OR NEW.cleanup_job_id IS DISTINCT FROM OLD.cleanup_job_id) THEN
        IF (to_jsonb(NEW)-ARRAY['status','cleanup_job_id']) IS DISTINCT FROM (to_jsonb(OLD)-ARRAY['status','cleanup_job_id'])
           OR NOT EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs cleanup
                WHERE cleanup.dataset_id=OLD.dataset_id
                  AND cleanup.authorization_transaction_id=txid_current()
                  AND cleanup.authorization_backend_pid=pg_backend_pid()
                  AND ((cleanup.authorization_operation='enqueue' AND cleanup.status='queued'
                        AND OLD.status IN ('building','failed') AND OLD.cleanup_job_id IS NULL
                        AND NEW.status='deleting' AND NEW.cleanup_job_id=cleanup.cleanup_id
                        AND cleanup.job_ids=(SELECT array_agg(job_id ORDER BY job_id) FROM ml.historical_dataset_jobs
                            WHERE dataset_id=OLD.dataset_id)
                        AND NOT EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE dataset_id=OLD.dataset_id
                            AND status NOT IN ('failed','partial','interrupted','cancelled'))
                        AND NOT EXISTS(SELECT 1 FROM ml.historical_dataset_jobs
                            WHERE (job_id=ANY(cleanup.job_ids) AND parent_job_id IS NOT NULL AND NOT(parent_job_id=ANY(cleanup.job_ids)))
                               OR (parent_job_id=ANY(cleanup.job_ids) AND NOT(job_id=ANY(cleanup.job_ids)))))
                    OR (cleanup.authorization_operation='cancel' AND cleanup.status='cancelled'
                        AND cleanup.destructive_started_at IS NULL AND cleanup.deleted_counts=ml.historical_cleanup_counts(NULL,'{}'::bigint[])
                        AND OLD.status='deleting' AND OLD.cleanup_job_id=cleanup.cleanup_id
                        AND NEW.status=cleanup.previous_dataset_status AND NEW.cleanup_job_id IS NULL))) THEN
            RAISE EXCEPTION 'Cleanup fence may only change in its validated acceptance or pre-delete cancellation' USING ERRCODE='23514';
        END IF;
        RETURN NEW;
    END IF;
    IF TG_OP = 'DELETE' THEN
""");

    private static string JobGuardSql => ReplaceOnce(
        Extract(HistoricalDatasetPublicationGuards.InstallSql, "historical_job_guard"),
        "    IF TG_OP='DELETE' THEN\n        RAISE EXCEPTION 'Historical preparation job audit cannot be deleted' USING ERRCODE='23514';\n    END IF;",
        """
    IF TG_OP='DELETE' THEN RETURN OLD; END IF;
    IF (TG_OP='INSERT' AND ml.historical_cleanup_request_deleted(NEW.idempotency_key))
       OR EXISTS(SELECT 1 FROM ml.historical_player_datasets
            WHERE dataset_id=NEW.dataset_id AND status='deleting')
       OR EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs cleanup
            WHERE cleanup.status NOT IN ('succeeded','cancelled')
              AND (NEW.job_id=ANY(cleanup.job_ids) OR NEW.parent_job_id=ANY(cleanup.job_ids))) THEN
        RAISE EXCEPTION 'Historical request scope is reserved for permanent cleanup' USING ERRCODE='23514';
    END IF;
""");

    private static string DeleteGuardsSql
    {
        get
        {
            var sql = new List<string>();
            foreach (var name in new[] { "historical_day_guard", "historical_player_day_guard", "historical_window_guard", "historical_window_half_guard" })
            {
                var original = Extract(HistoricalDatasetStateGuards.InstallSql, name);
                var begin = original.IndexOf("    IF TG_OP='DELETE' THEN", StringComparison.Ordinal);
                var end = original.IndexOf("    END IF;", begin, StringComparison.Ordinal) + "    END IF;".Length;
                sql.Add(original[..begin] + "    IF TG_OP='DELETE' THEN RETURN OLD; END IF;" + original[end..]);
            }
            sql.Add("""
CREATE FUNCTION ml.historical_cleanup_delete_statement()
RETURNS trigger LANGUAGE plpgsql AS $guard$
DECLARE cleanup ml.historical_cleanup_jobs%ROWTYPE; invalid boolean; expected_phase text;
BEGIN
    expected_phase := CASE TG_TABLE_NAME
        WHEN 'historical_player_window_halves' THEN 'halves'
        WHEN 'historical_player_windows' THEN 'windows'
        WHEN 'historical_player_days' THEN 'playerDays'
        WHEN 'historical_dataset_days' THEN 'days'
        WHEN 'historical_dataset_jobs' THEN 'finalize' END;
    SELECT * INTO cleanup FROM ml.historical_cleanup_jobs
        WHERE authorization_transaction_id=txid_current() AND authorization_backend_pid=pg_backend_pid()
          AND authorization_operation='batch' AND status='running' AND phase=expected_phase
          AND lease_expires_at>clock_timestamp();
    IF NOT FOUND THEN RAISE EXCEPTION 'Historical deletion requires a current cleanup batch' USING ERRCODE='23514'; END IF;
    IF cleanup.dataset_id IS NOT NULL AND NOT EXISTS(SELECT 1 FROM ml.historical_player_datasets
        WHERE dataset_id=cleanup.dataset_id AND status='deleting' AND cleanup_job_id=cleanup.cleanup_id
            AND published_at IS NULL AND manifest_hash IS NULL) THEN
        RAISE EXCEPTION 'Historical deletion requires its exact unpublished dataset fence' USING ERRCODE='23514';
    END IF;
    IF TG_TABLE_NAME IN ('historical_player_window_halves','historical_player_windows') THEN
        SELECT EXISTS(SELECT 1 FROM deleted_rows old_row
            LEFT JOIN ml.historical_player_days player ON player.player_day_id=old_row.player_day_id
            WHERE player.dataset_id IS DISTINCT FROM cleanup.dataset_id) INTO invalid;
    ELSIF TG_TABLE_NAME='historical_dataset_jobs' THEN
        SELECT EXISTS(SELECT 1 FROM deleted_rows old_row WHERE NOT(old_row.job_id=ANY(cleanup.job_ids))
            OR old_row.dataset_id IS DISTINCT FROM cleanup.dataset_id
            OR old_row.status NOT IN ('failed','partial','interrupted','cancelled')
            OR (old_row.parent_job_id IS NOT NULL AND NOT(old_row.parent_job_id=ANY(cleanup.job_ids)))) INTO invalid;
    ELSE
        SELECT EXISTS(SELECT 1 FROM deleted_rows old_row WHERE old_row.dataset_id IS DISTINCT FROM cleanup.dataset_id) INTO invalid;
    END IF;
    IF invalid THEN RAISE EXCEPTION 'Historical cleanup batch contains an unauthorized row' USING ERRCODE='23514'; END IF;
    RETURN NULL;
END;
$guard$;
CREATE TRIGGER historical_cleanup_days_delete AFTER DELETE ON ml.historical_dataset_days
REFERENCING OLD TABLE AS deleted_rows FOR EACH STATEMENT EXECUTE FUNCTION ml.historical_cleanup_delete_statement();
CREATE TRIGGER historical_cleanup_players_delete AFTER DELETE ON ml.historical_player_days
REFERENCING OLD TABLE AS deleted_rows FOR EACH STATEMENT EXECUTE FUNCTION ml.historical_cleanup_delete_statement();
CREATE TRIGGER historical_cleanup_windows_delete AFTER DELETE ON ml.historical_player_windows
REFERENCING OLD TABLE AS deleted_rows FOR EACH STATEMENT EXECUTE FUNCTION ml.historical_cleanup_delete_statement();
CREATE TRIGGER historical_cleanup_halves_delete AFTER DELETE ON ml.historical_player_window_halves
REFERENCING OLD TABLE AS deleted_rows FOR EACH STATEMENT EXECUTE FUNCTION ml.historical_cleanup_delete_statement();
CREATE TRIGGER historical_cleanup_production_jobs_delete AFTER DELETE ON ml.historical_dataset_jobs
REFERENCING OLD TABLE AS deleted_rows FOR EACH STATEMENT EXECUTE FUNCTION ml.historical_cleanup_delete_statement();
""");
            return string.Join("\n", sql);
        }
    }

    private const string SchemaSql = """
CREATE TABLE ml.historical_cleanup_jobs (
    cleanup_id uuid PRIMARY KEY,
    idempotency_key text NOT NULL UNIQUE,
    job_id bigint NOT NULL,
    dataset_id bigint,
    season_end_year smallint NOT NULL,
    job_ids bigint[] NOT NULL,
    request_key_hashes text[] NOT NULL,
    scope_fingerprint text NOT NULL,
    confirmation_text text NOT NULL,
    expected_counts jsonb NOT NULL,
    deleted_counts jsonb NOT NULL DEFAULT '{"jobs":0,"datasets":0,"days":0,"playerDays":0,"windows":0,"halves":0}',
    previous_dataset_status text,
    status text NOT NULL DEFAULT 'queued',
    phase text NOT NULL DEFAULT 'validate',
    checkpoint jsonb NOT NULL DEFAULT '{}',
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    started_at timestamptz,
    completed_at timestamptz,
    destructive_started_at timestamptz,
    heartbeat_at timestamptz,
    lease_owner text,
    lease_expires_at timestamptz,
    lease_epoch bigint NOT NULL DEFAULT 0,
    attempt_count integer NOT NULL DEFAULT 0,
    error_code text,
    message text,
    authorization_transaction_id bigint,
    authorization_backend_pid integer,
    authorization_operation text,
    CONSTRAINT historical_cleanup_jobs_shape CHECK(job_id>0 AND cardinality(job_ids)>0 AND job_id=ANY(job_ids)
        AND cardinality(request_key_hashes)=cardinality(job_ids) AND array_position(request_key_hashes,NULL) IS NULL
        AND btrim(idempotency_key)<>'' AND length(idempotency_key)<=160 AND scope_fingerprint ~ '^[a-f0-9]{64}$'
        AND jsonb_typeof(expected_counts)='object' AND jsonb_typeof(deleted_counts)='object'
        AND status IN ('queued','running','pause_requested','paused','failed','succeeded','cancelled')
        AND phase IN ('validate','halves','windows','playerDays','days','finalize','completed')
        AND lease_epoch>=0 AND attempt_count>=0)
);
CREATE UNIQUE INDEX historical_cleanup_jobs_open_dataset ON ml.historical_cleanup_jobs(dataset_id)
    WHERE dataset_id IS NOT NULL AND status NOT IN ('succeeded','cancelled');
CREATE UNIQUE INDEX historical_cleanup_jobs_open_unbound_job ON ml.historical_cleanup_jobs(job_id)
    WHERE dataset_id IS NULL AND status NOT IN ('succeeded','cancelled');
CREATE INDEX historical_cleanup_jobs_poll ON ml.historical_cleanup_jobs(status,created_at);
CREATE INDEX historical_cleanup_jobs_season ON ml.historical_cleanup_jobs(season_end_year,created_at DESC);
CREATE INDEX historical_cleanup_jobs_request_hashes ON ml.historical_cleanup_jobs USING gin(request_key_hashes);
-- Parents are deliberately narrow and ordered exactly like child PKs. Combined with the
-- parent checkpoint predicate this avoids rescanning wide rows from unrelated datasets.
CREATE INDEX historical_player_days_cleanup_cursor ON ml.historical_player_days(dataset_id,player_day_id);
ALTER TABLE ml.historical_player_datasets ADD CONSTRAINT historical_player_datasets_cleanup_fkey
    FOREIGN KEY(cleanup_job_id) REFERENCES ml.historical_cleanup_jobs(cleanup_id) ON DELETE RESTRICT;
CREATE TRIGGER historical_cleanup_jobs_no_delete BEFORE DELETE ON ml.historical_cleanup_jobs
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_immutable_change();
CREATE FUNCTION ml.historical_cleanup_job_integrity()
RETURNS trigger LANGUAGE plpgsql AS $guard$
BEGIN
    IF (SELECT array_agg(key ORDER BY key) FROM jsonb_each(NEW.expected_counts))
        IS DISTINCT FROM ARRAY['datasets','days','halves','jobs','playerDays','windows']::text[]
       OR (SELECT array_agg(key ORDER BY key) FROM jsonb_each(NEW.deleted_counts))
        IS DISTINCT FROM ARRAY['datasets','days','halves','jobs','playerDays','windows']::text[]
       OR EXISTS(SELECT 1 FROM jsonb_each_text(NEW.expected_counts) counter
            WHERE counter.value IS NULL OR counter.value !~ '^[0-9]+$')
       OR EXISTS(SELECT 1 FROM jsonb_each_text(NEW.deleted_counts) counter
            WHERE counter.value IS NULL OR counter.value !~ '^[0-9]+$'
                OR counter.value::bigint>(NEW.expected_counts->>counter.key)::bigint) THEN
        RAISE EXCEPTION 'Cleanup counters must be nonnegative and bounded by their confirmed scope' USING ERRCODE='23514';
    END IF;
    IF NEW.authorization_transaction_id IS NOT NULL AND
        (NEW.authorization_transaction_id<>txid_current() OR NEW.authorization_backend_pid<>pg_backend_pid()
            OR NEW.authorization_operation NOT IN ('enqueue','cancel','batch')) THEN
        RAISE EXCEPTION 'Cleanup transaction authorization is not current' USING ERRCODE='23514';
    END IF;
    IF TG_OP='UPDATE' THEN
        IF OLD.status='cancelled' AND OLD.authorization_transaction_id=txid_current()
           AND OLD.authorization_backend_pid=pg_backend_pid() AND OLD.authorization_operation='cancel'
           AND NEW.authorization_transaction_id IS NULL AND NEW.authorization_backend_pid IS NULL
           AND NEW.authorization_operation IS NULL
           AND (to_jsonb(NEW)-ARRAY['authorization_transaction_id','authorization_backend_pid','authorization_operation'])
                = (to_jsonb(OLD)-ARRAY['authorization_transaction_id','authorization_backend_pid','authorization_operation']) THEN
            RETURN NEW;
        END IF;
        IF OLD.status IN ('succeeded','cancelled')
           OR (to_jsonb(NEW)-ARRAY['status','phase','checkpoint','deleted_counts','started_at','completed_at','destructive_started_at',
                'heartbeat_at','lease_owner','lease_expires_at','lease_epoch','attempt_count','error_code','message',
                'authorization_transaction_id','authorization_backend_pid','authorization_operation']) IS DISTINCT FROM
              (to_jsonb(OLD)-ARRAY['status','phase','checkpoint','deleted_counts','started_at','completed_at','destructive_started_at',
                'heartbeat_at','lease_owner','lease_expires_at','lease_epoch','attempt_count','error_code','message',
                'authorization_transaction_id','authorization_backend_pid','authorization_operation'])
           OR NEW.lease_epoch<OLD.lease_epoch OR NEW.attempt_count<OLD.attempt_count
           OR (OLD.destructive_started_at IS NOT NULL AND NEW.destructive_started_at IS DISTINCT FROM OLD.destructive_started_at)
           OR EXISTS(SELECT 1 FROM jsonb_each_text(NEW.deleted_counts) counter
                WHERE counter.value::bigint<(OLD.deleted_counts->>counter.key)::bigint)
           OR NOT (NEW.status=OLD.status
                OR (OLD.status='queued' AND NEW.status IN ('running','paused','cancelled'))
                OR (OLD.status='running' AND NEW.status IN ('pause_requested','failed','succeeded','cancelled'))
                OR (OLD.status='pause_requested' AND NEW.status IN ('paused','failed','cancelled'))
                OR (OLD.status IN ('paused','failed') AND NEW.status IN ('queued','cancelled')))
           OR (NEW.status='cancelled' AND (NEW.destructive_started_at IS NOT NULL
                OR EXISTS(SELECT 1 FROM jsonb_each_text(NEW.deleted_counts) counter WHERE counter.value::bigint<>0)))
           OR (NEW.status='succeeded' AND (NEW.deleted_counts<>NEW.expected_counts OR NEW.phase<>'completed')) THEN
            RAISE EXCEPTION 'Cleanup identity, committed progress and terminal evidence are immutable' USING ERRCODE='23514';
        END IF;
    ELSIF NEW.status<>'queued' OR NEW.phase<>'validate' OR NEW.lease_epoch<>0 OR NEW.attempt_count<>0
        OR EXISTS(SELECT 1 FROM jsonb_each_text(NEW.deleted_counts) counter WHERE counter.value::bigint<>0) THEN
        RAISE EXCEPTION 'Cleanup jobs start queued without deletion progress' USING ERRCODE='23514';
    END IF;
    RETURN NEW;
END;
$guard$;
CREATE TRIGGER historical_cleanup_jobs_integrity BEFORE INSERT OR UPDATE ON ml.historical_cleanup_jobs
FOR EACH ROW EXECUTE FUNCTION ml.historical_cleanup_job_integrity();
""";

    private const string FunctionsSql = """
CREATE OR REPLACE FUNCTION ml.historical_cleanup_request_deleted(request_key text)
RETURNS boolean LANGUAGE sql STABLE AS $guard$
    SELECT EXISTS(SELECT 1 FROM ml.historical_cleanup_receipts
        WHERE request_key_hashes @> ARRAY[encode(sha256(convert_to(request_key,'UTF8')),'hex')])
        OR EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs WHERE status<>'cancelled'
            AND request_key_hashes @> ARRAY[encode(sha256(convert_to(request_key,'UTF8')),'hex')]);
$guard$;

CREATE OR REPLACE FUNCTION ml.historical_cleanup_scope_allows(dataset_key bigint,job_key bigint)
RETURNS boolean LANGUAGE sql STABLE AS $guard$
    SELECT EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs cleanup
        WHERE cleanup.authorization_transaction_id=txid_current()
          AND cleanup.authorization_backend_pid=pg_backend_pid() AND cleanup.authorization_operation='batch'
          AND cleanup.status='running' AND cleanup.phase='finalize' AND cleanup.lease_expires_at>clock_timestamp()
          AND ((dataset_key IS NOT NULL AND cleanup.dataset_id=dataset_key)
            OR (job_key IS NOT NULL AND job_key=ANY(cleanup.job_ids))));
$guard$;

CREATE FUNCTION ml.historical_cleanup_counts(dataset_key bigint,job_keys bigint[])
RETURNS jsonb LANGUAGE sql STABLE AS $guard$
    SELECT jsonb_build_object(
        'jobs',(SELECT count(*) FROM ml.historical_dataset_jobs WHERE job_id=ANY(job_keys)),
        'datasets',(SELECT count(*) FROM ml.historical_player_datasets WHERE dataset_id=dataset_key),
        'days',(SELECT count(*) FROM ml.historical_dataset_days WHERE dataset_id=dataset_key),
        'playerDays',(SELECT count(*) FROM ml.historical_player_days WHERE dataset_id=dataset_key),
        'windows',(SELECT count(*) FROM ml.historical_player_windows window_row
            JOIN ml.historical_player_days player USING(player_day_id) WHERE player.dataset_id=dataset_key),
        'halves',(SELECT count(*) FROM ml.historical_player_window_halves half
            JOIN ml.historical_player_days player USING(player_day_id) WHERE player.dataset_id=dataset_key));
$guard$;

CREATE FUNCTION ml.historical_cleanup_job_json(cleanup_key uuid)
RETURNS jsonb LANGUAGE sql STABLE AS $guard$
    SELECT jsonb_build_object('cleanupId',cleanup_id,'idempotencyKey',idempotency_key,'jobId',job_id,
        'datasetId',dataset_id,'seasonEndYear',season_end_year,'jobIds',to_jsonb(job_ids),
        'scopeFingerprint',scope_fingerprint,'expectedCounts',expected_counts,'deletedCounts',deleted_counts,
        'status',status,'phase',phase,'checkpoint',checkpoint,'createdAt',created_at,'startedAt',started_at,
        'completedAt',completed_at,'destructiveStartedAt',destructive_started_at,'heartbeatAt',heartbeat_at,
        'leaseOwner',lease_owner,'leaseExpiresAt',lease_expires_at,'leaseEpoch',lease_epoch,'attemptCount',attempt_count,
        'errorCode',error_code,'message',message,
        'canPause',status IN ('queued','running'),
        'canResume',status IN ('paused','failed'),
        'canCancel',destructive_started_at IS NULL AND status NOT IN ('succeeded','cancelled'),
        'receipt',CASE WHEN status='succeeded' THEN ml.historical_cleanup_receipt_json(cleanup_id,false) ELSE NULL END)
    FROM ml.historical_cleanup_jobs WHERE cleanup_id=cleanup_key;
$guard$;
CREATE FUNCTION ml.historical_cleanup_get(cleanup_key uuid)
RETURNS jsonb LANGUAGE sql STABLE AS $guard$ SELECT ml.historical_cleanup_job_json(cleanup_key); $guard$;
CREATE FUNCTION ml.historical_cleanup_find(request_key text)
RETURNS jsonb LANGUAGE sql STABLE AS $guard$
    SELECT COALESCE((SELECT ml.historical_cleanup_job_json(cleanup_id) FROM ml.historical_cleanup_jobs WHERE idempotency_key=request_key),
        (SELECT ml.historical_cleanup_receipt_json(cleanup_id,true) FROM ml.historical_cleanup_receipts WHERE idempotency_key=request_key));
$guard$;
CREATE FUNCTION ml.historical_cleanup_list(season_filter integer,dataset_filter bigint,status_filter text,result_limit integer)
RETURNS jsonb LANGUAGE sql STABLE AS $guard$
    SELECT COALESCE(jsonb_agg(ml.historical_cleanup_job_json(cleanup_id) ORDER BY created_at DESC,cleanup_id),'[]'::jsonb)
    FROM (SELECT cleanup_id,created_at FROM ml.historical_cleanup_jobs
        WHERE (season_filter IS NULL OR season_end_year=season_filter)
          AND (dataset_filter IS NULL OR dataset_id=dataset_filter)
          AND (status_filter IS NULL OR status=status_filter)
        ORDER BY created_at DESC,cleanup_id LIMIT LEAST(GREATEST(COALESCE(result_limit,100),1),500)) items;
$guard$;
CREATE FUNCTION ml.historical_cleanup_list(season_filter integer)
RETURNS jsonb LANGUAGE sql STABLE AS $guard$ SELECT ml.historical_cleanup_list(season_filter,NULL,NULL,500); $guard$;

CREATE FUNCTION ml.historical_cleanup_enqueue(target_job bigint,request_key text,expected_fingerprint text,confirmation text)
RETURNS jsonb LANGUAGE plpgsql AS $guard$
DECLARE preview jsonb; existing ml.historical_cleanup_jobs%ROWTYPE; receipt ml.historical_cleanup_receipts%ROWTYPE;
    target ml.historical_dataset_jobs%ROWTYPE; before_dataset jsonb; before_jobs jsonb; after_jobs jsonb;
    ids bigint[]; hashes text[]; cleanup_key uuid:=gen_random_uuid(); expected_confirmation text;
BEGIN
    IF target_job IS NULL OR target_job<=0 OR request_key IS NULL OR btrim(request_key)='' OR length(request_key)>160
       OR expected_fingerprint IS NULL OR expected_fingerprint !~ '^[a-f0-9]{64}$' THEN
        RAISE EXCEPTION 'Invalid historical cleanup request' USING ERRCODE='22023';
    END IF;
    -- Replays do not require the original records, even after finalization.
    SELECT * INTO existing FROM ml.historical_cleanup_jobs WHERE idempotency_key=request_key;
    IF FOUND THEN
        IF existing.job_id<>target_job OR existing.scope_fingerprint<>expected_fingerprint THEN
            RAISE EXCEPTION 'Cleanup key belongs to another selection' USING ERRCODE='P0001';
        END IF;
        IF confirmation IS DISTINCT FROM existing.confirmation_text THEN
            RAISE EXCEPTION 'Cleanup confirmation mismatch' USING ERRCODE='22023';
        END IF;
        RETURN ml.historical_cleanup_job_json(existing.cleanup_id);
    END IF;
    SELECT * INTO receipt FROM ml.historical_cleanup_receipts WHERE idempotency_key=request_key;
    IF FOUND THEN
        expected_confirmation:=CASE WHEN receipt.dataset_id IS NULL THEN 'ÇALIŞMA #'||receipt.job_id||' SİL'
            ELSE 'VERİ SETİ #'||receipt.dataset_id||' SİL' END;
        IF receipt.job_id<>target_job OR receipt.scope_fingerprint<>expected_fingerprint THEN
            RAISE EXCEPTION 'Cleanup key belongs to another selection' USING ERRCODE='P0001'; END IF;
        IF confirmation IS DISTINCT FROM expected_confirmation THEN
            RAISE EXCEPTION 'Cleanup confirmation mismatch' USING ERRCODE='22023'; END IF;
        RETURN ml.historical_cleanup_receipt_json(receipt.cleanup_id,true);
    END IF;
    SELECT * INTO target FROM ml.historical_dataset_jobs WHERE job_id=target_job;
    IF NOT FOUND THEN RAISE EXCEPTION 'Historical cleanup target not found' USING ERRCODE='P0002'; END IF;
    SELECT to_jsonb(dataset) INTO before_dataset FROM ml.historical_player_datasets dataset WHERE dataset_id=target.dataset_id;
    SELECT jsonb_agg(to_jsonb(job) ORDER BY job_id),array_agg(job_id ORDER BY job_id)
        INTO before_jobs,ids FROM ml.historical_dataset_jobs job
        WHERE (target.dataset_id IS NOT NULL AND dataset_id=target.dataset_id)
           OR (target.dataset_id IS NULL AND job_id=target_job);
    -- Expensive counts deliberately happen BEFORE the shared admission lock.
    preview:=ml.historical_cleanup_preview(target_job);
    PERFORM pg_advisory_xact_lock(186872682,2);
    -- A concurrent identical acceptance is replayed after admission.
    SELECT * INTO existing FROM ml.historical_cleanup_jobs WHERE idempotency_key=request_key;
    IF FOUND THEN
        IF existing.job_id<>target_job OR existing.scope_fingerprint<>expected_fingerprint
           OR existing.confirmation_text IS DISTINCT FROM confirmation THEN
            RAISE EXCEPTION 'Cleanup key belongs to another selection' USING ERRCODE='P0001'; END IF;
        RETURN ml.historical_cleanup_job_json(existing.cleanup_id);
    END IF;
    IF preview->>'scopeFingerprint' IS DISTINCT FROM expected_fingerprint THEN
        RAISE EXCEPTION 'Historical cleanup preview changed' USING ERRCODE='P0001'; END IF;
    IF NOT (preview->>'canDelete')::boolean THEN
        RAISE EXCEPTION 'Historical cleanup scope is protected' USING ERRCODE='P0001'; END IF;
    IF confirmation IS DISTINCT FROM preview->>'confirmationText' THEN
        RAISE EXCEPTION 'Cleanup confirmation mismatch' USING ERRCODE='22023'; END IF;
    PERFORM job_id FROM ml.historical_dataset_jobs WHERE job_id=ANY(ids) ORDER BY job_id FOR UPDATE;
    IF target.dataset_id IS NOT NULL THEN
        PERFORM pg_advisory_xact_lock(hashtextextended('historical-dataset-write:'||target.dataset_id,0));
        PERFORM dataset_id FROM ml.historical_player_datasets WHERE dataset_id=target.dataset_id FOR UPDATE;
        IF (SELECT to_jsonb(dataset) FROM ml.historical_player_datasets dataset WHERE dataset_id=target.dataset_id)
            IS DISTINCT FROM before_dataset THEN
            RAISE EXCEPTION 'Historical cleanup dataset changed' USING ERRCODE='P0001'; END IF;
    END IF;
    SELECT jsonb_agg(to_jsonb(job) ORDER BY job_id) INTO after_jobs FROM ml.historical_dataset_jobs job
        WHERE (target.dataset_id IS NOT NULL AND dataset_id=target.dataset_id)
           OR (target.dataset_id IS NULL AND job_id=target_job);
    IF after_jobs IS DISTINCT FROM before_jobs OR EXISTS(SELECT 1 FROM ml.historical_dataset_jobs
        WHERE parent_job_id=ANY(ids) AND NOT(job_id=ANY(ids))) THEN
        RAISE EXCEPTION 'Historical cleanup job scope changed' USING ERRCODE='P0001'; END IF;
    IF EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs WHERE status NOT IN ('succeeded','cancelled')
        AND (dataset_id=target.dataset_id OR target_job=ANY(job_ids))) THEN
        RAISE EXCEPTION 'Historical cleanup scope already reserved' USING ERRCODE='P0001'; END IF;
    SELECT array_agg(encode(sha256(convert_to(idempotency_key,'UTF8')),'hex') ORDER BY job_id)
        INTO hashes FROM ml.historical_dataset_jobs WHERE job_id=ANY(ids);
    INSERT INTO ml.historical_cleanup_jobs(cleanup_id,idempotency_key,job_id,dataset_id,season_end_year,job_ids,
        request_key_hashes,scope_fingerprint,confirmation_text,expected_counts,previous_dataset_status,
        authorization_transaction_id,authorization_backend_pid,authorization_operation)
    VALUES(cleanup_key,request_key,target_job,target.dataset_id,target.season_end_year,ids,hashes,
        expected_fingerprint,confirmation,preview->'counts',before_dataset->>'status',txid_current(),pg_backend_pid(),'enqueue');
    IF target.dataset_id IS NOT NULL THEN
        UPDATE ml.historical_player_datasets SET status='deleting',cleanup_job_id=cleanup_key WHERE dataset_id=target.dataset_id;
    END IF;
    UPDATE ml.historical_cleanup_jobs SET authorization_transaction_id=NULL,authorization_backend_pid=NULL,
        authorization_operation=NULL WHERE cleanup_id=cleanup_key;
    RETURN ml.historical_cleanup_job_json(cleanup_key);
END;
$guard$;

-- Retain old receipt replays, but never allow an old client/backend to start a monolithic delete.
CREATE OR REPLACE FUNCTION ml.historical_cleanup_delete(target_job bigint,request_key text,expected_fingerprint text,confirmation text)
RETURNS jsonb LANGUAGE plpgsql AS $guard$
DECLARE receipt ml.historical_cleanup_receipts%ROWTYPE; expected_confirmation text;
BEGIN
    SELECT * INTO receipt FROM ml.historical_cleanup_receipts WHERE idempotency_key=request_key;
    IF NOT FOUND THEN RAISE EXCEPTION 'Use durable historical cleanup acceptance' USING ERRCODE='P0001'; END IF;
    expected_confirmation:=CASE WHEN receipt.dataset_id IS NULL THEN 'ÇALIŞMA #'||receipt.job_id||' SİL'
        ELSE 'VERİ SETİ #'||receipt.dataset_id||' SİL' END;
    IF receipt.job_id IS DISTINCT FROM target_job OR receipt.scope_fingerprint IS DISTINCT FROM expected_fingerprint THEN
        RAISE EXCEPTION 'Cleanup key belongs to another selection' USING ERRCODE='P0001'; END IF;
    IF confirmation IS DISTINCT FROM expected_confirmation THEN
        RAISE EXCEPTION 'Cleanup confirmation mismatch' USING ERRCODE='22023'; END IF;
    RETURN ml.historical_cleanup_receipt_json(receipt.cleanup_id,true);
END;
$guard$;

CREATE FUNCTION ml.historical_cleanup_control(cleanup_key uuid,action text)
RETURNS jsonb LANGUAGE plpgsql AS $guard$
DECLARE cleanup ml.historical_cleanup_jobs%ROWTYPE;
BEGIN
    SELECT * INTO cleanup FROM ml.historical_cleanup_jobs WHERE cleanup_id=cleanup_key FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Historical cleanup job not found' USING ERRCODE='P0002'; END IF;
    IF action='pause' THEN
        IF cleanup.status='queued' THEN
            UPDATE ml.historical_cleanup_jobs SET status='paused' WHERE cleanup_id=cleanup_key;
        ELSIF cleanup.status='running' THEN
            UPDATE ml.historical_cleanup_jobs SET status='pause_requested' WHERE cleanup_id=cleanup_key;
        ELSIF cleanup.status NOT IN ('paused','pause_requested') THEN
            RAISE EXCEPTION 'Cleanup cannot be paused in its current state' USING ERRCODE='P0001'; END IF;
    ELSIF action IN ('resume','retry') THEN
        IF cleanup.status IN ('paused','failed') THEN
            UPDATE ml.historical_cleanup_jobs SET status='queued',completed_at=NULL,error_code=NULL,message=NULL,
                lease_owner=NULL,lease_expires_at=NULL WHERE cleanup_id=cleanup_key;
        ELSIF cleanup.status NOT IN ('queued','running') THEN
            RAISE EXCEPTION 'Cleanup cannot be resumed in its current state' USING ERRCODE='P0001'; END IF;
    ELSIF action='cancel' THEN
        IF cleanup.status='cancelled' THEN RETURN ml.historical_cleanup_job_json(cleanup_key); END IF;
        IF cleanup.destructive_started_at IS NOT NULL OR cleanup.status='succeeded'
           OR cleanup.deleted_counts<>ml.historical_cleanup_counts(NULL,'{}'::bigint[]) THEN
            RAISE EXCEPTION 'Committed cleanup cannot be cancelled; pause or resume the same job' USING ERRCODE='P0001'; END IF;
        UPDATE ml.historical_cleanup_jobs SET status='cancelled',completed_at=clock_timestamp(),lease_owner=NULL,
            lease_expires_at=NULL,lease_epoch=lease_epoch+1,authorization_transaction_id=txid_current(),
            authorization_backend_pid=pg_backend_pid(),authorization_operation='cancel' WHERE cleanup_id=cleanup_key;
        IF cleanup.dataset_id IS NOT NULL THEN
            UPDATE ml.historical_player_datasets SET status=cleanup.previous_dataset_status,cleanup_job_id=NULL
                WHERE dataset_id=cleanup.dataset_id AND cleanup_job_id=cleanup_key AND status='deleting';
            IF NOT FOUND THEN RAISE EXCEPTION 'Cleanup fence changed before cancellation' USING ERRCODE='P0001'; END IF;
        END IF;
        UPDATE ml.historical_cleanup_jobs SET authorization_transaction_id=NULL,authorization_backend_pid=NULL,
            authorization_operation=NULL WHERE cleanup_id=cleanup_key;
    ELSE RAISE EXCEPTION 'Unknown cleanup action' USING ERRCODE='22023'; END IF;
    RETURN ml.historical_cleanup_job_json(cleanup_key);
END;
$guard$;
CREATE FUNCTION ml.historical_cleanup_action(cleanup_key uuid,action text)
RETURNS jsonb LANGUAGE sql AS $guard$ SELECT ml.historical_cleanup_control(cleanup_key,action); $guard$;

CREATE FUNCTION ml.historical_cleanup_claim(owner text,lease_seconds integer)
RETURNS jsonb LANGUAGE plpgsql AS $guard$
DECLARE cleanup ml.historical_cleanup_jobs%ROWTYPE;
BEGIN
    IF owner IS NULL OR btrim(owner)='' OR length(owner)>160 OR lease_seconds IS NULL OR lease_seconds NOT BETWEEN 1 AND 300 THEN
        RAISE EXCEPTION 'Invalid cleanup lease' USING ERRCODE='22023'; END IF;
    UPDATE ml.historical_cleanup_jobs SET status='paused',lease_owner=NULL,lease_expires_at=NULL
        WHERE status='pause_requested' AND lease_expires_at<=clock_timestamp();
    SELECT * INTO cleanup FROM ml.historical_cleanup_jobs
        WHERE status='queued' OR (status='running' AND lease_expires_at<=clock_timestamp())
        ORDER BY created_at,cleanup_id FOR UPDATE SKIP LOCKED LIMIT 1;
    IF NOT FOUND THEN RETURN NULL; END IF;
    UPDATE ml.historical_cleanup_jobs SET status='running',lease_owner=owner,
        lease_expires_at=clock_timestamp()+make_interval(secs=>lease_seconds),lease_epoch=lease_epoch+1,
        attempt_count=attempt_count+1,started_at=COALESCE(started_at,clock_timestamp()),heartbeat_at=clock_timestamp(),
        error_code=NULL,message=NULL WHERE cleanup_id=cleanup.cleanup_id;
    RETURN ml.historical_cleanup_job_json(cleanup.cleanup_id);
END;
$guard$;

CREATE FUNCTION ml.historical_cleanup_fail(cleanup_key uuid,owner text,epoch bigint,code text,error_message text)
RETURNS jsonb LANGUAGE plpgsql AS $guard$
BEGIN
    UPDATE ml.historical_cleanup_jobs SET status='failed',error_code=left(code,120),message=left(error_message,2000),
        heartbeat_at=clock_timestamp(),completed_at=clock_timestamp(),lease_owner=NULL,lease_expires_at=NULL,
        authorization_transaction_id=NULL,authorization_backend_pid=NULL,authorization_operation=NULL
        WHERE cleanup_id=cleanup_key AND lease_owner=owner AND lease_epoch=epoch
          AND status IN ('running','pause_requested');
    IF NOT FOUND THEN RAISE EXCEPTION 'Cleanup lease is no longer current' USING ERRCODE='P0001'; END IF;
    RETURN ml.historical_cleanup_job_json(cleanup_key);
END;
$guard$;

CREATE FUNCTION ml.historical_cleanup_batch(cleanup_key uuid,owner text,epoch bigint,batch_size integer,lease_seconds integer)
RETURNS jsonb LANGUAGE plpgsql AS $guard$
DECLARE cleanup ml.historical_cleanup_jobs%ROWTYPE; amount bigint:=0; last_key jsonb; next_phase text;
    remaining jsonb; deleted_jobs bigint:=0; job_amount bigint; zero_counts jsonb;
BEGIN
    IF batch_size IS NULL OR batch_size NOT BETWEEN 1 AND 10000 OR lease_seconds IS NULL OR lease_seconds NOT BETWEEN 1 AND 300 THEN
        RAISE EXCEPTION 'Invalid cleanup batch settings' USING ERRCODE='22023'; END IF;
    SELECT * INTO cleanup FROM ml.historical_cleanup_jobs WHERE cleanup_id=cleanup_key FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'Historical cleanup job not found' USING ERRCODE='P0002'; END IF;
    IF cleanup.lease_owner IS DISTINCT FROM owner OR cleanup.lease_epoch IS DISTINCT FROM epoch
       OR cleanup.lease_expires_at IS NULL OR cleanup.lease_expires_at<=clock_timestamp()
       OR cleanup.status NOT IN ('running','pause_requested') THEN
        RAISE EXCEPTION 'Cleanup lease is no longer current' USING ERRCODE='P0001'; END IF;
    IF cleanup.status='pause_requested' THEN
        UPDATE ml.historical_cleanup_jobs SET status='paused',lease_owner=NULL,lease_expires_at=NULL,
            heartbeat_at=clock_timestamp() WHERE cleanup_id=cleanup_key;
        RETURN ml.historical_cleanup_job_json(cleanup_key);
    END IF;
    -- Same target lock order as producers: original jobs, dataset advisory, dataset row.
    PERFORM job_id FROM ml.historical_dataset_jobs WHERE job_id=ANY(cleanup.job_ids) ORDER BY job_id FOR UPDATE;
    IF cleanup.dataset_id IS NOT NULL THEN
        PERFORM pg_advisory_xact_lock(hashtextextended('historical-dataset-write:'||cleanup.dataset_id,0));
        PERFORM dataset_id FROM ml.historical_player_datasets WHERE dataset_id=cleanup.dataset_id
            AND status='deleting' AND cleanup_job_id=cleanup_key FOR UPDATE;
        IF NOT FOUND THEN RAISE EXCEPTION 'Cleanup dataset fence is no longer current' USING ERRCODE='P0001'; END IF;
    END IF;
    UPDATE ml.historical_cleanup_jobs SET lease_expires_at=clock_timestamp()+make_interval(secs=>lease_seconds),
        heartbeat_at=clock_timestamp(),authorization_transaction_id=txid_current(),
        authorization_backend_pid=pg_backend_pid(),authorization_operation='batch' WHERE cleanup_id=cleanup_key;
    IF cleanup.phase='validate' THEN
        remaining:=ml.historical_cleanup_counts(cleanup.dataset_id,cleanup.job_ids);
        IF remaining IS DISTINCT FROM cleanup.expected_counts
           OR EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE job_id=ANY(cleanup.job_ids)
                AND status NOT IN ('failed','partial','interrupted','cancelled'))
           OR EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE dataset_id=cleanup.dataset_id
                AND NOT(job_id=ANY(cleanup.job_ids)))
           OR EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE parent_job_id=ANY(cleanup.job_ids)
                AND NOT(job_id=ANY(cleanup.job_ids))) THEN
            RAISE EXCEPTION 'Confirmed cleanup scope changed before the first deletion' USING ERRCODE='P0001'; END IF;
        next_phase:=CASE WHEN cleanup.dataset_id IS NULL THEN 'finalize' ELSE 'halves' END;
    ELSIF cleanup.phase='halves' THEN
        WITH candidates AS (
            SELECT half.player_day_id,half.window_size,half.scope FROM ml.historical_player_window_halves half
            JOIN ml.historical_player_days player USING(player_day_id)
            WHERE player.dataset_id=cleanup.dataset_id
              AND player.player_day_id>=COALESCE((cleanup.checkpoint->>0)::bigint,0)
              AND (half.player_day_id,half.window_size,half.scope)>(COALESCE((cleanup.checkpoint->>0)::bigint,0),
                  COALESCE((cleanup.checkpoint->>1)::integer,-1),COALESCE(cleanup.checkpoint->>2,''))
            ORDER BY half.player_day_id,half.window_size,half.scope LIMIT batch_size
        ), removed AS (
            DELETE FROM ml.historical_player_window_halves half USING candidates c
            WHERE (half.player_day_id,half.window_size,half.scope)=(c.player_day_id,c.window_size,c.scope)
            RETURNING half.player_day_id,half.window_size,half.scope
        ) SELECT count(*),(SELECT jsonb_build_array(player_day_id,window_size,scope) FROM removed
            ORDER BY player_day_id DESC,window_size DESC,scope DESC LIMIT 1) INTO amount,last_key FROM removed;
        IF amount=0 THEN next_phase:='windows'; END IF;
    ELSIF cleanup.phase='windows' THEN
        WITH candidates AS (
            SELECT window_row.player_day_id,window_row.window_size FROM ml.historical_player_windows window_row
            JOIN ml.historical_player_days player USING(player_day_id)
            WHERE player.dataset_id=cleanup.dataset_id
              AND player.player_day_id>=COALESCE((cleanup.checkpoint->>0)::bigint,0)
              AND (window_row.player_day_id,window_row.window_size)>(COALESCE((cleanup.checkpoint->>0)::bigint,0),
                  COALESCE((cleanup.checkpoint->>1)::integer,-1))
            ORDER BY window_row.player_day_id,window_row.window_size LIMIT batch_size
        ), removed AS (
            DELETE FROM ml.historical_player_windows window_row USING candidates c
            WHERE (window_row.player_day_id,window_row.window_size)=(c.player_day_id,c.window_size)
            RETURNING window_row.player_day_id,window_row.window_size
        ) SELECT count(*),(SELECT jsonb_build_array(player_day_id,window_size) FROM removed
            ORDER BY player_day_id DESC,window_size DESC LIMIT 1) INTO amount,last_key FROM removed;
        IF amount=0 THEN next_phase:='playerDays'; END IF;
    ELSIF cleanup.phase='playerDays' THEN
        WITH candidates AS (
            SELECT player_day_id FROM ml.historical_player_days WHERE dataset_id=cleanup.dataset_id
              AND player_day_id>COALESCE((cleanup.checkpoint->>0)::bigint,0) ORDER BY player_day_id LIMIT batch_size
        ), removed AS (
            DELETE FROM ml.historical_player_days player USING candidates c WHERE player.player_day_id=c.player_day_id
            RETURNING player.player_day_id
        ) SELECT count(*),jsonb_build_array(max(player_day_id)) INTO amount,last_key FROM removed;
        IF amount=0 THEN next_phase:='days'; END IF;
    ELSIF cleanup.phase='days' THEN
        WITH candidates AS (
            SELECT as_of_date_exclusive FROM ml.historical_dataset_days WHERE dataset_id=cleanup.dataset_id
              AND as_of_date_exclusive>COALESCE((cleanup.checkpoint->>0)::date,'0001-01-01'::date)
            ORDER BY as_of_date_exclusive LIMIT batch_size
        ), removed AS (
            DELETE FROM ml.historical_dataset_days day_row USING candidates c
            WHERE day_row.dataset_id=cleanup.dataset_id AND day_row.as_of_date_exclusive=c.as_of_date_exclusive
            RETURNING day_row.as_of_date_exclusive
        ) SELECT count(*),jsonb_build_array(max(as_of_date_exclusive)) INTO amount,last_key FROM removed;
        IF amount=0 THEN next_phase:='finalize'; END IF;
    ELSIF cleanup.phase='finalize' THEN
        zero_counts:=ml.historical_cleanup_counts(NULL,'{}'::bigint[]);
        remaining:=ml.historical_cleanup_counts(cleanup.dataset_id,cleanup.job_ids);
        IF (remaining-ARRAY['jobs','datasets']) IS DISTINCT FROM (zero_counts-ARRAY['jobs','datasets'])
           OR (cleanup.deleted_counts-ARRAY['jobs','datasets']) IS DISTINCT FROM (cleanup.expected_counts-ARRAY['jobs','datasets'])
           OR remaining->'jobs' IS DISTINCT FROM cleanup.expected_counts->'jobs'
           OR remaining->'datasets' IS DISTINCT FROM cleanup.expected_counts->'datasets' THEN
            RAISE EXCEPTION 'Cleanup final counts do not match the confirmed scope' USING ERRCODE='P0001'; END IF;
        WHILE EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE job_id=ANY(cleanup.job_ids)) LOOP
            DELETE FROM ml.historical_dataset_jobs job WHERE job_id=ANY(cleanup.job_ids)
                AND NOT EXISTS(SELECT 1 FROM ml.historical_dataset_jobs child WHERE child.parent_job_id=job.job_id);
            GET DIAGNOSTICS job_amount=ROW_COUNT;
            IF job_amount=0 THEN RAISE EXCEPTION 'Cleanup retry links changed' USING ERRCODE='P0001'; END IF;
            deleted_jobs:=deleted_jobs+job_amount;
        END LOOP;
        IF deleted_jobs<>(cleanup.expected_counts->>'jobs')::bigint THEN
            RAISE EXCEPTION 'Cleanup final job count changed' USING ERRCODE='P0001'; END IF;
        IF cleanup.dataset_id IS NOT NULL THEN
            DELETE FROM ml.historical_player_datasets WHERE dataset_id=cleanup.dataset_id AND status='deleting'
                AND cleanup_job_id=cleanup_key AND published_at IS NULL AND manifest_hash IS NULL;
            IF NOT FOUND THEN RAISE EXCEPTION 'Cleanup final dataset is protected' USING ERRCODE='P0001'; END IF;
        END IF;
        IF NOT EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs WHERE cleanup_id=cleanup_key AND lease_owner=owner
            AND lease_epoch=epoch AND lease_expires_at>clock_timestamp()) THEN
            RAISE EXCEPTION 'Cleanup lease expired during finalization' USING ERRCODE='P0001'; END IF;
        INSERT INTO ml.historical_cleanup_receipts(cleanup_id,idempotency_key,job_id,dataset_id,season_end_year,job_ids,
            request_key_hashes,scope_fingerprint,counts_json,transaction_id,deleted_at)
        VALUES(cleanup_key,cleanup.idempotency_key,cleanup.job_id,cleanup.dataset_id,cleanup.season_end_year,
            cleanup.job_ids,cleanup.request_key_hashes,cleanup.scope_fingerprint,cleanup.expected_counts,txid_current(),clock_timestamp());
        UPDATE ml.historical_cleanup_jobs SET status='succeeded',phase='completed',deleted_counts=expected_counts,
            checkpoint='{}',completed_at=clock_timestamp(),heartbeat_at=clock_timestamp(),
            destructive_started_at=COALESCE(destructive_started_at,clock_timestamp()),lease_owner=NULL,lease_expires_at=NULL,
            authorization_transaction_id=NULL,authorization_backend_pid=NULL,authorization_operation=NULL WHERE cleanup_id=cleanup_key;
        RETURN ml.historical_cleanup_job_json(cleanup_key);
    ELSE RAISE EXCEPTION 'Cleanup phase is not executable' USING ERRCODE='P0001'; END IF;
    IF NOT EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs WHERE cleanup_id=cleanup_key AND lease_owner=owner
        AND lease_epoch=epoch AND lease_expires_at>clock_timestamp()) THEN
        RAISE EXCEPTION 'Cleanup lease expired during its batch' USING ERRCODE='P0001'; END IF;
    UPDATE ml.historical_cleanup_jobs SET
        deleted_counts=CASE WHEN amount>0 THEN jsonb_set(deleted_counts,ARRAY[cleanup.phase],
            to_jsonb((deleted_counts->>cleanup.phase)::bigint+amount)) ELSE deleted_counts END,
        destructive_started_at=CASE WHEN amount>0 THEN COALESCE(destructive_started_at,clock_timestamp()) ELSE destructive_started_at END,
        phase=COALESCE(next_phase,phase),checkpoint=CASE WHEN next_phase IS NOT NULL THEN '{}'::jsonb
            WHEN amount>0 THEN last_key ELSE checkpoint END,heartbeat_at=clock_timestamp(),
        authorization_transaction_id=NULL,authorization_backend_pid=NULL,authorization_operation=NULL WHERE cleanup_id=cleanup_key;
    IF EXISTS(SELECT 1 FROM ml.historical_cleanup_jobs job CROSS JOIN LATERAL jsonb_each_text(job.deleted_counts) counter
        WHERE job.cleanup_id=cleanup_key AND counter.value::bigint>(job.expected_counts->>counter.key)::bigint) THEN
        RAISE EXCEPTION 'Cleanup counters exceeded the confirmed scope' USING ERRCODE='P0001'; END IF;
    RETURN ml.historical_cleanup_job_json(cleanup_key);
END;
$guard$;
""";
}

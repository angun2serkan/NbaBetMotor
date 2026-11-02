namespace NbaBetMotor.Infrastructure.DataAccess.Migrations.Sql;

/// <summary>Exact-scope transactional deletion; normal immutable guards remain in force.</summary>
public static class HistoricalCleanupGuards
{
    public static string InstallSql => CoreSql + "\n" + string.Join("\n", Names.Select(name =>
        Augment(Function(name), name)));

    public static string RemoveSql => string.Join("\n", Names.Select(Function)) + "\n" + """
DROP FUNCTION ml.historical_cleanup_delete(bigint,text,text,text);
DROP FUNCTION ml.historical_cleanup_receipt_json(uuid,boolean);
DROP FUNCTION ml.historical_cleanup_preview(bigint);
DROP FUNCTION ml.historical_cleanup_request_deleted(text);
DROP FUNCTION ml.historical_cleanup_scope_allows(bigint,bigint);
DROP TRIGGER historical_cleanup_receipt_immutable ON ml.historical_cleanup_receipts;
""";

    public const string RefuseAuditDowngradeSql = """
DO $guard$ BEGIN
    IF EXISTS(SELECT 1 FROM ml.historical_cleanup_receipts) THEN
        RAISE EXCEPTION 'Cannot remove permanent historical cleanup evidence' USING ERRCODE='23514';
    END IF;
END $guard$;
""";

    private static readonly string[] Names = ["historical_day_guard", "historical_player_day_guard", "historical_window_guard", "historical_window_half_guard", "historical_job_guard"];

    private static string Function(string name)
    {
        var sql = name == "historical_job_guard" ? HistoricalDatasetPublicationGuards.InstallSql : HistoricalDatasetStateGuards.InstallSql;
        var marker = "FUNCTION ml." + name + "()";
        var point = sql.IndexOf(marker, StringComparison.Ordinal);
        var start = sql.LastIndexOf("CREATE", point, StringComparison.Ordinal);
        var end = sql.IndexOf("$guard$;", point, StringComparison.Ordinal) + "$guard$;".Length;
        if (point < 0 || start < 0 || end < point) throw new InvalidOperationException("Historical cleanup guard definition not found: " + name);
        return sql[start..end].Replace("CREATE FUNCTION", "CREATE OR REPLACE FUNCTION", StringComparison.Ordinal);
    }

    private static string Augment(string sql, string name)
    {
        var scope = name switch
        {
            "historical_job_guard" => "ml.historical_cleanup_scope_allows(NULL,OLD.job_id)",
            "historical_window_guard" or "historical_window_half_guard" => "ml.historical_cleanup_scope_allows((SELECT dataset_id FROM ml.historical_player_days WHERE player_day_id=OLD.player_day_id),NULL)",
            _ => "ml.historical_cleanup_scope_allows(OLD.dataset_id,NULL)"
        };
        const string marker = "    IF TG_OP='DELETE' THEN\n";
        if (sql.IndexOf(marker, StringComparison.Ordinal) < 0 || sql.IndexOf(marker, sql.IndexOf(marker, StringComparison.Ordinal) + marker.Length, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException("Cleanup DELETE replacement must match once: " + name);
        return sql.Replace(marker, marker + "        IF " + scope + " THEN RETURN OLD; END IF;\n", StringComparison.Ordinal);
    }

    private const string CoreSql = """
CREATE FUNCTION ml.historical_cleanup_request_deleted(request_key text)
RETURNS boolean LANGUAGE sql STABLE AS $guard$
    SELECT EXISTS(SELECT 1 FROM ml.historical_cleanup_receipts
        WHERE request_key_hashes @> ARRAY[encode(sha256(convert_to(request_key,'UTF8')),'hex')]);
$guard$;

CREATE FUNCTION ml.historical_cleanup_scope_allows(dataset_key bigint, job_key bigint)
RETURNS boolean LANGUAGE sql STABLE AS $guard$
    SELECT EXISTS(SELECT 1 FROM ml.historical_cleanup_receipts receipt
        WHERE receipt.cleanup_id = CASE WHEN current_setting('nbm.historical_cleanup_id',true)
            ~ '^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$'
            THEN current_setting('nbm.historical_cleanup_id',true)::uuid END
          AND receipt.transaction_id=txid_current()
          AND ((dataset_key IS NOT NULL AND receipt.dataset_id=dataset_key)
            OR (job_key IS NOT NULL AND job_key=ANY(receipt.job_ids))));
$guard$;

CREATE TRIGGER historical_cleanup_receipt_immutable BEFORE UPDATE OR DELETE ON ml.historical_cleanup_receipts
FOR EACH ROW EXECUTE FUNCTION ml.card_storage_immutable_change();

CREATE FUNCTION ml.historical_cleanup_preview(target_job bigint)
RETURNS jsonb LANGUAGE plpgsql STABLE AS $guard$
DECLARE target ml.historical_dataset_jobs%ROWTYPE; dataset ml.historical_player_datasets%ROWTYPE;
    ids bigint[]; jobs_json jsonb; counts jsonb; blockers jsonb := '[]'::jsonb;
    fingerprint text; confirmation text; days_count bigint := 0; players_count bigint := 0;
    windows_count bigint := 0; halves_count bigint := 0;
BEGIN
    SELECT * INTO target FROM ml.historical_dataset_jobs WHERE job_id=target_job;
    IF NOT FOUND THEN RAISE EXCEPTION 'Historical cleanup target not found' USING ERRCODE='P0002'; END IF;
    IF target.dataset_id IS NOT NULL THEN
        SELECT * INTO dataset FROM ml.historical_player_datasets WHERE dataset_id=target.dataset_id;
        IF NOT FOUND THEN RAISE EXCEPTION 'Historical cleanup dataset not found' USING ERRCODE='P0002'; END IF;
        SELECT array_agg(job_id ORDER BY job_id),jsonb_agg(to_jsonb(job) ORDER BY job_id)
            INTO ids,jobs_json FROM ml.historical_dataset_jobs job WHERE dataset_id=target.dataset_id;
        IF dataset.status NOT IN ('building','failed') OR dataset.manifest_hash IS NOT NULL OR dataset.published_at IS NOT NULL THEN
            blockers := blockers || jsonb_build_array('Yayımlanmış veya yayın kanıtı bulunan veri seti silinemez.');
        END IF;
        SELECT count(*) INTO days_count FROM ml.historical_dataset_days WHERE dataset_id=target.dataset_id;
        SELECT count(*) INTO players_count FROM ml.historical_player_days WHERE dataset_id=target.dataset_id;
        SELECT count(*) INTO windows_count FROM ml.historical_player_windows window_row
            JOIN ml.historical_player_days player ON player.player_day_id=window_row.player_day_id WHERE player.dataset_id=target.dataset_id;
        SELECT count(*) INTO halves_count FROM ml.historical_player_window_halves half
            JOIN ml.historical_player_days player ON player.player_day_id=half.player_day_id WHERE player.dataset_id=target.dataset_id;
        confirmation := 'VERİ SETİ #' || target.dataset_id || ' SİL';
    ELSE
        ids := ARRAY[target.job_id]; jobs_json := jsonb_build_array(to_jsonb(target));
        confirmation := 'ÇALIŞMA #' || target.job_id || ' SİL';
    END IF;
    IF EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE job_id=ANY(ids)
        AND status NOT IN ('failed','partial','interrupted','cancelled')) THEN
        blockers := blockers || jsonb_build_array('Kapsamdaki çalışmaların tamamı durmuş ve tamamlanamamış olmalıdır.');
    END IF;
    IF EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE job_id=ANY(ids)
        AND parent_job_id IS NOT NULL AND NOT(parent_job_id=ANY(ids)))
       OR EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE parent_job_id=ANY(ids) AND NOT(job_id=ANY(ids))) THEN
        blockers := blockers || jsonb_build_array('Bu çalışmaların kapsam dışında kalan yeniden deneme bağlantıları var; bağlı kayıtlar korunur.');
    END IF;
    IF EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE status IN ('queued','capturing','running','cancel_requested','prepared'))
       OR EXISTS(SELECT 1 FROM ml.daily_card_jobs WHERE status IN ('queued','capturing','running','cancel_requested','prepared'))
       OR EXISTS(SELECT 1 FROM ml.annual_card_jobs WHERE status IN ('queued','capturing','running','cancel_requested','prepared')) THEN
        blockers := blockers || jsonb_build_array('Bir oyuncu kartı üretimi devam ediyor. Temizlemeden önce çalışan üretimleri tamamlayın veya durdurun.');
    END IF;
    counts := jsonb_build_object('jobs',cardinality(ids),'datasets',CASE WHEN target.dataset_id IS NULL THEN 0 ELSE 1 END,
        'days',days_count,'playerDays',players_count,'windows',windows_count,'halves',halves_count);
    fingerprint := encode(sha256(convert_to(jsonb_build_object('targetJobId',target_job,
        'dataset',CASE WHEN target.dataset_id IS NULL THEN NULL ELSE to_jsonb(dataset) END,
        'jobs',jobs_json,'counts',counts)::text,'UTF8')),'hex');
    RETURN jsonb_build_object('jobId',target_job,'seasonEndYear',target.season_end_year,'datasetId',target.dataset_id,
        'jobIds',to_jsonb(ids),'counts',counts,'canDelete',jsonb_array_length(blockers)=0,'blockers',blockers,
        'scopeFingerprint',fingerprint,'confirmationText',confirmation);
END;
$guard$;

CREATE FUNCTION ml.historical_cleanup_receipt_json(receipt_key uuid, replay boolean)
RETURNS jsonb LANGUAGE sql STABLE AS $guard$
    SELECT jsonb_build_object('cleanupId',cleanup_id,'jobId',job_id,'deletedDatasetId',dataset_id,
        'deletedJobIds',to_jsonb(job_ids),'counts',counts_json,'deletedAt',deleted_at,'reused',replay)
    FROM ml.historical_cleanup_receipts WHERE cleanup_id=receipt_key;
$guard$;

CREATE FUNCTION ml.historical_cleanup_delete(target_job bigint, request_key text, expected_fingerprint text, confirmation text)
RETURNS jsonb LANGUAGE plpgsql AS $guard$
DECLARE existing ml.historical_cleanup_receipts%ROWTYPE; target ml.historical_dataset_jobs%ROWTYPE;
    preview jsonb; ids bigint[]; key_hashes text[]; receipt_key uuid := gen_random_uuid(); row_count bigint;
    actual_days bigint; actual_players bigint; actual_windows bigint; actual_halves bigint;
    deleted_jobs integer := 0; expected_confirmation text;
BEGIN
    IF target_job<=0 OR btrim(request_key)='' OR length(request_key)>160 OR expected_fingerprint !~ '^[a-f0-9]{64}$' THEN
        RAISE EXCEPTION 'Invalid historical cleanup request' USING ERRCODE='22023';
    END IF;
    -- This admission lock also serializes retry, capture binding, claim and publication.
    PERFORM pg_advisory_xact_lock(186872682,2);
    SELECT * INTO existing FROM ml.historical_cleanup_receipts WHERE idempotency_key=request_key;
    IF FOUND THEN
        expected_confirmation := CASE WHEN existing.dataset_id IS NULL THEN 'ÇALIŞMA #' || existing.job_id || ' SİL'
            ELSE 'VERİ SETİ #' || existing.dataset_id || ' SİL' END;
        IF existing.job_id<>target_job OR existing.scope_fingerprint<>expected_fingerprint THEN
            RAISE EXCEPTION 'Cleanup key belongs to another selection' USING ERRCODE='P0001';
        END IF;
        IF confirmation IS DISTINCT FROM expected_confirmation THEN
            RAISE EXCEPTION 'Cleanup confirmation mismatch' USING ERRCODE='22023';
        END IF;
        RETURN ml.historical_cleanup_receipt_json(existing.cleanup_id,true);
    END IF;
    SELECT * INTO target FROM ml.historical_dataset_jobs WHERE job_id=target_job;
    IF NOT FOUND THEN RAISE EXCEPTION 'Historical cleanup target not found' USING ERRCODE='P0002'; END IF;
    IF target.dataset_id IS NOT NULL THEN
        -- Producers lock job before dataset. Match that order even for delayed revoked producers.
        PERFORM job_id FROM ml.historical_dataset_jobs WHERE dataset_id=target.dataset_id ORDER BY job_id FOR UPDATE;
        PERFORM pg_advisory_xact_lock(hashtextextended('historical-dataset-write:' || target.dataset_id,0));
        PERFORM dataset_id FROM ml.historical_player_datasets WHERE dataset_id=target.dataset_id FOR UPDATE;
    ELSE
        PERFORM job_id FROM ml.historical_dataset_jobs WHERE job_id=target_job FOR UPDATE;
    END IF;
    preview := ml.historical_cleanup_preview(target_job);
    IF preview->>'scopeFingerprint' IS DISTINCT FROM expected_fingerprint THEN
        RAISE EXCEPTION 'Historical cleanup preview changed' USING ERRCODE='P0001';
    END IF;
    IF NOT (preview->>'canDelete')::boolean THEN
        RAISE EXCEPTION 'Historical cleanup scope is protected' USING ERRCODE='P0001';
    END IF;
    IF confirmation IS DISTINCT FROM preview->>'confirmationText' THEN
        RAISE EXCEPTION 'Historical cleanup confirmation mismatch' USING ERRCODE='22023';
    END IF;
    SELECT array_agg(value::bigint ORDER BY value::bigint) INTO ids FROM jsonb_array_elements_text(preview->'jobIds');
    SELECT array_agg(encode(sha256(convert_to(idempotency_key,'UTF8')),'hex') ORDER BY job_id)
        INTO key_hashes FROM ml.historical_dataset_jobs WHERE job_id=ANY(ids);
    INSERT INTO ml.historical_cleanup_receipts(cleanup_id,idempotency_key,job_id,dataset_id,season_end_year,job_ids,request_key_hashes,
        scope_fingerprint,counts_json,transaction_id,deleted_at)
    VALUES(receipt_key,request_key,target_job,target.dataset_id,target.season_end_year,ids,key_hashes,expected_fingerprint,
        preview->'counts',txid_current(),clock_timestamp());
    PERFORM set_config('nbm.historical_cleanup_id',receipt_key::text,true);
    IF target.dataset_id IS NOT NULL THEN
        DELETE FROM ml.historical_player_window_halves half USING ml.historical_player_days player
            WHERE half.player_day_id=player.player_day_id AND player.dataset_id=target.dataset_id;
        GET DIAGNOSTICS actual_halves = ROW_COUNT;
        DELETE FROM ml.historical_player_windows window_row USING ml.historical_player_days player
            WHERE window_row.player_day_id=player.player_day_id AND player.dataset_id=target.dataset_id;
        GET DIAGNOSTICS actual_windows = ROW_COUNT;
        DELETE FROM ml.historical_player_days WHERE dataset_id=target.dataset_id;
        GET DIAGNOSTICS actual_players = ROW_COUNT;
        DELETE FROM ml.historical_dataset_days WHERE dataset_id=target.dataset_id;
        GET DIAGNOSTICS actual_days = ROW_COUNT;
        IF actual_halves<>(preview#>>'{counts,halves}')::bigint OR actual_windows<>(preview#>>'{counts,windows}')::bigint
           OR actual_players<>(preview#>>'{counts,playerDays}')::bigint OR actual_days<>(preview#>>'{counts,days}')::bigint THEN
            RAISE EXCEPTION 'Cleanup counts changed before deletion' USING ERRCODE='P0001';
        END IF;
    END IF;
    -- Retry parents are RESTRICT FKs. Delete leaves before their parents, never unlink history by UPDATE.
    WHILE EXISTS(SELECT 1 FROM ml.historical_dataset_jobs WHERE job_id=ANY(ids)) LOOP
        DELETE FROM ml.historical_dataset_jobs job WHERE job_id=ANY(ids)
            AND NOT EXISTS(SELECT 1 FROM ml.historical_dataset_jobs child WHERE child.parent_job_id=job.job_id);
        GET DIAGNOSTICS row_count = ROW_COUNT;
        IF row_count=0 THEN RAISE EXCEPTION 'Cleanup retry links changed' USING ERRCODE='P0001'; END IF;
        deleted_jobs := deleted_jobs + row_count;
    END LOOP;
    IF deleted_jobs<>cardinality(ids) THEN RAISE EXCEPTION 'Cleanup job counts changed' USING ERRCODE='P0001'; END IF;
    IF target.dataset_id IS NOT NULL THEN
        DELETE FROM ml.historical_player_datasets WHERE dataset_id=target.dataset_id AND status IN ('building','failed')
            AND published_at IS NULL AND manifest_hash IS NULL;
        GET DIAGNOSTICS row_count = ROW_COUNT;
        IF row_count<>1 THEN RAISE EXCEPTION 'Cleanup dataset became protected' USING ERRCODE='P0001'; END IF;
    END IF;
    PERFORM set_config('nbm.historical_cleanup_id','',true);
    RETURN ml.historical_cleanup_receipt_json(receipt_key,false);
END;
$guard$;
""";
}

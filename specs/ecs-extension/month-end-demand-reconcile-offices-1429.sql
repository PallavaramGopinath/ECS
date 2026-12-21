-- ECS 1429, due 2026-12-01. Run BEFORE 41a installation, in a new psql -X -f
-- session without an enclosing transaction. See companion .md for operation.
-- The index is shared by all branches. Only the 27 listed 1429 rows may change.
\set ON_ERROR_STOP on
\if :{?mode}
\else
  \set mode preview
\endif
\if :{?expected_db}
\else
  \set expected_db ''
\endif
\if :{?confirm}
\else
  \set confirm ''
\endif
\if :{?review_ref}
\else
  \set review_ref ''
\endif
SELECT :'mode'='preview' AS is_preview, :'mode'='apply' AS do_apply \gset
BEGIN;
\if :is_preview
  SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY;
\endif
SET LOCAL search_path = pg_catalog, public, pg_temp;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '120s';
SET LOCAL client_min_messages = notice;
SET LOCAL row_security = off;
SET LOCAL extra_float_digits = 3;
SELECT current_database(),inet_server_addr(),inet_server_port(),
       current_setting('transaction_read_only') AS read_only,
       set_config('officefix.mode', :'mode', true) AS mode,
       set_config('officefix.expected_db', :'expected_db', true) AS expected_db,
       set_config('officefix.review_ref', btrim(:'review_ref'), true) AS review_ref,
       set_config('officefix.approved', (:'confirm'='RECONCILE_1429_27')::text, true) AS approved;

DO $repair$
DECLARE
    run_mode constant text := current_setting('officefix.mode');
    db constant text := current_setting('officefix.expected_db');
    ref constant text := current_setting('officefix.review_ref');
    deleted_id constant numeric := 14290000094;
    live_id constant numeric := 14290000097;
    due constant date := date '2026-12-01';
    empty_voucher constant numeric := 14290000000;
    r record;
    orphan_ids numeric[] := '{}';
    duplicate_ids numeric[] := '{}';
    keep_ids numeric[] := '{}';
    targets numeric[];
    prior_status jsonb;
    expected_status jsonb;
    masters jsonb;
    details jsonb;
    changed bigint;
    done boolean;
BEGIN
    IF run_mode NOT IN ('preview','rehearse','apply')
       OR ((db<>'' OR run_mode<>'preview') AND db<>current_database())
       OR current_setting('server_version_num')::int<140000 THEN
        RAISE EXCEPTION 'Check mode, exact expected_db and PostgreSQL 14+';
    END IF;
    IF run_mode='apply' AND (db<>'ECS' OR nullif(ref,'') IS NULL
            OR NOT current_setting('officefix.approved')::boolean) THEN
        RAISE EXCEPTION 'Apply requires ECS, explicit confirmation and a review reference';
    END IF;
    IF run_mode='rehearse' AND lower(db)='ecs' THEN
        RAISE EXCEPTION 'Rehearse only on a separately named isolated restore';
    END IF;
    IF run_mode<>'preview' THEN
        IF NOT pg_try_advisory_xact_lock(hashtextextended('ECS:install:41a',0))
           OR NOT pg_try_advisory_xact_lock(hashtextextended('DP:1429',0)) THEN
            RAISE EXCEPTION 'Installer or Day End is busy';
        END IF;
        LOCK TABLE public.mem_demand_master, public.mem_demand, public.mem_demand_status
            IN SHARE ROW EXCLUSIVE MODE;
        LOCK TABLE public.gen_bank_name, public.mem_master, public.loan_trn, public.deposit_trn,
            public.termdeposit_trn, public.mem_trn, public.fin_voucher IN SHARE MODE;
    END IF;
    IF to_regclass('public.ecs41_install') IS NOT NULL OR to_regclass('public.ecs41_cutover') IS NOT NULL
       OR EXISTS (SELECT FROM pg_attribute WHERE attrelid='public.mem_demand_status'::regclass
                  AND attname='ecs41_version' AND NOT attisdropped) THEN
        RAISE EXCEPTION 'Pre-installation repair only. Review any partial or completed 41a installation';
    END IF;
    IF (SELECT count(*) FROM gen_bank_name WHERE brcode='1429')<>1
       OR NOT EXISTS (SELECT FROM gen_bank_name WHERE brcode='1429' AND bank_type=3) THEN
        RAISE EXCEPTION 'Branch 1429 missing or ambiguous';
    END IF;

    -- Production has one deleted calculation with stale statuses and one unposted
    -- preliminary. The posted-demand repair in spec 33 is not applicable here.
    IF (SELECT count(*) FROM mem_demand_master WHERE brcode='1429'
        AND demanddate=due AND NOT demandmaster_delete AND voc_status='V')<>1
       OR (SELECT count(*) FROM mem_demand_master m WHERE m.brcode='1429'
           AND m.demanddate=due AND m.voc_status='V'
           AND ((m.demand_id=deleted_id AND m.demandmaster_delete AND m.demandcalculationdate=date '2026-11-19')
             OR (m.demand_id=live_id AND NOT m.demandmaster_delete AND m.demandcalculationdate=date '2026-11-13'))
           AND NOT m.isdemandupdated AND NOT m.isrecoveryappropriated AND NOT m.isrecoveryupdated
           AND m.recoveryupdatedvoc_id=empty_voucher)<>2 THEN
        RAISE EXCEPTION 'Master dates, deletion, posting or recovery state changed';
    END IF;
    IF (SELECT count(*) FROM mem_demand WHERE brcode='1429' AND demand_id=deleted_id
             AND NOT is_active)<>2741
       OR (SELECT count(*) FROM mem_demand WHERE brcode='1429' AND demand_id=live_id
             AND is_active)<>2740
       OR (SELECT sum(total_demand::text::numeric) FROM mem_demand WHERE brcode='1429'
             AND demand_id=live_id) IS DISTINCT FROM 5494197::numeric
       OR EXISTS (SELECT FROM mem_demand d WHERE d.brcode='1429' AND d.demand_id IN (deleted_id,live_id)
           AND (d.is_active IS DISTINCT FROM (d.demand_id=live_id) OR d.demand_type='S'
            OR d.total_demand IS NULL OR d.is_appropriated IS NOT FALSE OR d.is_recovery_saved IS NOT FALSE
            OR d.voc_id IS NULL OR d.voc_id NOT IN (0,empty_voucher) OR d.recovery_id IS DISTINCT FROM 0
            OR d.total_collection IS DISTINCT FROM 0 OR d.loan_total_collection IS DISTINCT FROM 0
            OR d.deposit_total_collection IS DISTINCT FROM 0 OR d.debtor_total_collection IS DISTINCT FROM 0
            OR d.rd_total_receipt IS DISTINCT FROM 0 OR d.creditor_collection IS DISTINCT FROM 0
            OR d.dueby_total_collection IS DISTINCT FROM 0)) THEN
        RAISE EXCEPTION 'Detail counts, activity, preliminary total or financial evidence changed';
    END IF;
    IF EXISTS (SELECT FROM loan_trn WHERE brcode='1429' AND demand_id IN (deleted_id,live_id))
       OR EXISTS (SELECT FROM deposit_trn WHERE brcode='1429' AND demand_id IN (deleted_id,live_id))
       OR EXISTS (SELECT FROM termdeposit_trn WHERE brcode='1429' AND demand_id IN (deleted_id,live_id))
       OR EXISTS (SELECT FROM fin_voucher WHERE brcode='1429' AND
           (voc_id=empty_voucher OR voc_narration ~ '142900000(94|97)' OR voc_date::date=due))
       OR EXISTS (SELECT FROM mem_trn WHERE brcode='1429' AND
           (trn_date::date=due OR (trn_date::date BETWEEN date '2026-11-01' AND due
             AND (status='D' OR demand_amt<>0)))) THEN
        RAISE EXCEPTION 'Review new or ambiguous ledger or voucher evidence';
    END IF;
    -- A successful run may be verified again before the next business operation.
    done := to_regclass('public.ecs_1429_office_repair_audit') IS NOT NULL;
    IF done IS DISTINCT FROM (to_regclass('public.ux_mem_demand_status_active_office') IS NOT NULL) THEN
        RAISE EXCEPTION 'Partial reconciliation or unrelated index/audit object. Review before proceeding';
    END IF;
    IF (SELECT count(*) FROM mem_demand_status WHERE brcode='1429' AND demand_id IN (deleted_id,live_id))<>36
       OR EXISTS (SELECT FROM mem_demand_status s WHERE s.brcode='1429' AND s.demand_id IN (deleted_id,live_id)
           AND (s.is_appropriated IS NOT FALSE OR s.is_recovery_saved IS NOT FALSE
              OR s.voc_id IS DISTINCT FROM empty_voucher OR s.appropriated_by IS NOT NULL
              OR s.appropriated_on IS NOT NULL OR s.rejected_by IS NOT NULL
              OR s.rejected_on IS NOT NULL OR s.reject_reason IS NOT NULL)) THEN
        RAISE EXCEPTION 'Office population, voucher, approval or rejection history changed';
    END IF;

    FOR r IN SELECT * FROM (VALUES
        (14290000006,14290000928,14290000957,14290000966,14290000975),
        (14290000007,14290000929,14290000958,14290000967,14290000976),
        (14290000009,14290000931,14290000959,14290000968,14290000977),
        (14290000010,14290000932,14290000960,14290000969,14290000978),
        (14290000012,14290000934,14290000961,14290000970,14290000979),
        (14290000013,14290000935,14290000962,14290000971,14290000980),
        (14290000019,14290000936,14290000963,14290000972,14290000981),
        (14290000020,14290000937,14290000964,14290000973,14290000982),
        (14290000021,14290000938,14290000965,14290000974,14290000983)
    ) AS plan(office,orphan_id,keep_id,copy1,copy2)
    LOOP
        IF NOT EXISTS (SELECT FROM mem_demand_status WHERE brcode='1429' AND demand_id=deleted_id
                  AND office_id=r.office AND id=r.orphan_id AND is_active=(NOT done))
           OR NOT EXISTS (SELECT FROM mem_demand_status s WHERE s.brcode='1429' AND s.demand_id=live_id
                  AND s.office_id=r.office AND s.id IN (r.keep_id,r.copy1,r.copy2)
                  AND s.is_active=(s.id=r.keep_id OR NOT done)
                  HAVING count(DISTINCT s.id)=3 AND count(DISTINCT (to_jsonb(s)-'id'-'is_active'))=1)
           OR NOT EXISTS (SELECT FROM mem_demand d JOIN mem_master m USING(brcode,mem_id)
                  WHERE d.brcode='1429' AND d.demand_id=live_id AND d.is_active AND m.office_id=r.office)
        THEN RAISE EXCEPTION 'Review membership, office or status mismatch at %',r.office; END IF;
        orphan_ids := array_append(orphan_ids,r.orphan_id::numeric);
        duplicate_ids := duplicate_ids || ARRAY[r.copy1::numeric,r.copy2::numeric];
        keep_ids := array_append(keep_ids,r.keep_id::numeric);
        RAISE NOTICE 'Office % | deleted-demand status % | keep % | surplus %, %',
            r.office,r.orphan_id,r.keep_id,r.copy1,r.copy2;
    END LOOP;
    targets := orphan_ids || duplicate_ids;
    IF (SELECT count(DISTINCT x) FROM unnest(targets||keep_ids) x)<>36
       OR EXISTS (SELECT FROM mem_demand d LEFT JOIN mem_master m USING(brcode,mem_id)
               WHERE d.brcode='1429' AND d.demand_id=live_id AND d.is_active
               AND NOT EXISTS (SELECT FROM mem_demand_status s WHERE s.brcode=d.brcode
                   AND s.demand_id=d.demand_id AND s.office_id=m.office_id AND s.id=ANY(keep_ids)))
       OR EXISTS (SELECT FROM mem_demand_status s WHERE s.is_active
               AND NOT (s.brcode IS NOT DISTINCT FROM '1429' AND s.id=ANY(targets))
               GROUP BY s.brcode,s.demand_id,s.office_id HAVING count(*)>1) THEN
        RAISE EXCEPTION 'Unexpected office membership or another duplicate group prevents global uniqueness';
    END IF;
    IF NOT done AND run_mode='preview' THEN
        RAISE NOTICE 'Preview passed. Would deactivate 9 orphans and 18 surplus rows, keep 9, audit and create the shared unique index.';
        RETURN;
    END IF;

    IF NOT done THEN
        -- Preserve the complete expected status set including unrelated branches.
        SELECT jsonb_agg(to_jsonb(s) ORDER BY s.id) FILTER
                   (WHERE s.brcode='1429' AND s.id=ANY(targets)),
               jsonb_agg(CASE WHEN s.brcode='1429' AND s.id=ANY(targets)
                   THEN to_jsonb(s)||'{"is_active":false}'::jsonb ELSE to_jsonb(s) END ORDER BY s.id)
          INTO prior_status,expected_status FROM mem_demand_status s;
        SELECT jsonb_agg(to_jsonb(m) ORDER BY m.demand_id) INTO masters FROM mem_demand_master m
            WHERE m.brcode='1429' AND m.demanddate=due;
        SELECT jsonb_agg(to_jsonb(d) ORDER BY d.id) INTO details FROM mem_demand d
            WHERE d.brcode='1429' AND d.demand_id IN (deleted_id,live_id);

        CREATE TABLE public.ecs_1429_office_repair_audit (
            status_id numeric PRIMARY KEY, brcode text NOT NULL CHECK(brcode='1429'),
            demand_id numeric NOT NULL, office_id numeric NOT NULL, due_date date NOT NULL,
            reason text NOT NULL CHECK(reason IN ('deleted demand','duplicate')),
            before_row jsonb NOT NULL, after_row jsonb NOT NULL,
            review_ref text NOT NULL CHECK(btrim(review_ref)<>''),
            recorded_by text NOT NULL DEFAULT session_user,
            recorded_at timestamptz NOT NULL DEFAULT transaction_timestamp(),
            CHECK(before_row->'is_active'='true'::jsonb AND after_row->'is_active'='false'::jsonb
              AND before_row-'is_active'=after_row-'is_active')
        );
        REVOKE ALL ON public.ecs_1429_office_repair_audit FROM PUBLIC;
        UPDATE public.mem_demand_status s SET is_active=false
         WHERE s.brcode='1429' AND s.is_active AND
             ((s.demand_id=deleted_id AND s.id=ANY(orphan_ids))
              OR (s.demand_id=live_id AND s.id=ANY(duplicate_ids)));
        GET DIAGNOSTICS changed = ROW_COUNT;
        IF changed<>27 THEN RAISE EXCEPTION 'Expected 27 changes, got %',changed; END IF;

        INSERT INTO public.ecs_1429_office_repair_audit
            (status_id,brcode,demand_id,office_id,due_date,reason,before_row,after_row,review_ref)
        SELECT s.id,s.brcode,s.demand_id,s.office_id,due,
               CASE WHEN s.demand_id=deleted_id THEN 'deleted demand' ELSE 'duplicate' END,
               b.image,to_jsonb(s),CASE WHEN run_mode='rehearse' THEN 'rollback rehearsal' ELSE ref END
        FROM jsonb_array_elements(prior_status) b(image)
        JOIN mem_demand_status s ON s.id=(b.image->>'id')::numeric AND s.brcode='1429';

        CREATE UNIQUE INDEX ux_mem_demand_status_active_office
            ON public.mem_demand_status (brcode,demand_id,office_id) WHERE is_active;
        IF expected_status IS DISTINCT FROM (SELECT jsonb_agg(to_jsonb(s) ORDER BY s.id) FROM mem_demand_status s)
           OR masters IS DISTINCT FROM (SELECT jsonb_agg(to_jsonb(m) ORDER BY m.demand_id)
                 FROM mem_demand_master m WHERE m.brcode='1429' AND m.demanddate=due)
           OR details IS DISTINCT FROM (SELECT jsonb_agg(to_jsonb(d) ORDER BY d.id)
                 FROM mem_demand d WHERE d.brcode='1429' AND d.demand_id IN (deleted_id,live_id)) THEN
            RAISE EXCEPTION 'Unexpected status, master or detail change';
        END IF;
    END IF;

    IF (SELECT count(*) FROM public.ecs_1429_office_repair_audit)<>27
       OR (SELECT count(*) FROM public.ecs_1429_office_repair_audit a JOIN mem_demand_status s
            ON s.id=a.status_id AND s.brcode=a.brcode AND s.demand_id=a.demand_id AND s.office_id=a.office_id
            WHERE a.brcode='1429' AND a.due_date=due AND s.id=ANY(targets) AND NOT s.is_active
              AND a.after_row=to_jsonb(s) AND a.before_row=to_jsonb(s)||'{"is_active":true}'::jsonb
              AND a.reason=CASE WHEN s.demand_id=deleted_id THEN 'deleted demand' ELSE 'duplicate' END)<>27
       OR EXISTS (SELECT FROM mem_demand_status WHERE brcode='1429' AND demand_id=deleted_id AND is_active)
       OR (SELECT count(*) FROM mem_demand_status WHERE brcode='1429' AND demand_id=live_id
                 AND is_active AND id=ANY(keep_ids))<>9
       OR NOT EXISTS (SELECT FROM pg_index i WHERE i.indexrelid=to_regclass('public.ux_mem_demand_status_active_office')
            AND i.indrelid='public.mem_demand_status'::regclass AND i.indisunique AND i.indisvalid AND i.indisready
            AND i.indnkeyatts=3 AND i.indnatts=3 AND pg_get_expr(i.indpred,i.indrelid)='is_active'
            AND pg_get_indexdef(i.indexrelid,1,true)='brcode' AND pg_get_indexdef(i.indexrelid,2,true)='demand_id'
            AND pg_get_indexdef(i.indexrelid,3,true)='office_id') THEN
        RAISE EXCEPTION 'Office reconciliation audit, active rows or index verification failed';
    END IF;
    RAISE NOTICE 'Verified 9 inactive orphan rows, 18 inactive copies, 9 retained offices and valid unique index. Previously completed = %',done;
END
$repair$;
\if :do_apply
  COMMIT;
\else
  ROLLBACK;
\endif

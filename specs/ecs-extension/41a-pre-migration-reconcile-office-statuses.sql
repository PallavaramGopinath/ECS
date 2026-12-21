-- Spec 41a | one-time pre-migration reconciliation | ecs_test ONLY.
-- Case: ECS 1429, due 2026-12-01, nine active office statuses under one
-- soft-deleted master. Preserve the distinct live master and its recoveries.
-- This file is independent of the 41a installer. Run it BEFORE installation.
-- Dedicated session, whole file, stop on error. ROLLBACK on any failure.
--
-- 1. Leave apply_change=false for preview. Read NOTICE output. Preview uses
--    SELECTs only inside the DO block, with no persistent or temporary DDL.
-- 2. Reconcile the IDs, voucher history and office list against source records.
--    Back up the database and stop writers. In a reviewed working copy, supply
--    the two master IDs, sorted status ID array and a change reference below.
--    Set apply_change=true only for that approved run. Never weaken a guard.
-- 3. Apply rechecks after locking, archives both row images and commits only
--    after verification. Rerun preview to confirm no remaining candidates.
--    No ledger, voucher, master or detail is repaired by this file.
BEGIN;
SET LOCAL search_path = pg_catalog, public, pg_temp;
SET LOCAL lock_timeout = '5s';
SET LOCAL extra_float_digits = 3;
SET LOCAL client_min_messages = notice;
DO $reconcile$
DECLARE
    apply_change CONSTANT boolean := false;
    reviewed_deleted_id CONSTANT numeric := NULL;
    reviewed_live_id CONSTANT numeric := NULL;
    reviewed_status_ids CONSTANT numeric[] := ARRAY[]::numeric[];
    change_reference CONSTANT text := '';

    branch CONSTANT text := '1429';
    due CONSTANT date := DATE '2026-12-01';
    zero_id CONSTANT numeric := 14290000000; -- BranchScopedId.Floor('1429')
    case_key CONSTANT text := '41a/1429/2026-12-01/orphan-offices';
    deleted_id numeric;
    live_id numeric;
    deleted_count bigint;
    live_count bigint;
    ids numeric[];
    office_ids numeric[];
    target_rows bigint;
    inactive_rows bigint;
    live_offices bigint;
    live_saved bigint;
    detail_count bigint;
    changed bigint;
    before_other jsonb;
    before_masters jsonb;
    before_candidates jsonb;
    previous_count bigint;
    audit_table regclass;
BEGIN
    IF current_database()<>'ecs_test' THEN
        RAISE EXCEPTION 'This reconciliation is restricted to ecs_test';
    END IF;
    IF apply_change THEN
        IF reviewed_deleted_id IS NULL OR reviewed_live_id IS NULL
            OR reviewed_deleted_id=reviewed_live_id OR cardinality(reviewed_status_ids)<>9
            OR nullif(btrim(change_reference),'') IS NULL THEN
            RAISE EXCEPTION 'Apply requires both reviewed demand IDs, nine sorted status IDs and a change reference';
        END IF;
        IF NOT pg_try_advisory_xact_lock(hashtextextended('ECS:install:41a',0))
            OR NOT pg_try_advisory_xact_lock(hashtextextended('DP:'||branch,0)) THEN
            RAISE EXCEPTION '41a installation or branch writer is busy';
        END IF;
        LOCK TABLE public.mem_demand_master, public.mem_demand, public.mem_demand_status
            IN SHARE ROW EXCLUSIVE MODE;
        LOCK TABLE public.gen_bank_name, public.loan_trn, public.deposit_trn, public.termdeposit_trn
            IN SHARE MODE;
        IF to_regclass('public.ecs41_install') IS NOT NULL THEN
            RAISE EXCEPTION 'Pre-migration repair cannot run after 41a installation';
        END IF;
    END IF;
    IF (SELECT count(*) FROM gen_bank_name WHERE brcode=branch)<>1
       OR NOT EXISTS(SELECT FROM gen_bank_name WHERE brcode=branch AND bank_type=3) THEN
        RAISE EXCEPTION 'Expected one ECS branch 1429';
    END IF;

    -- Locate the deleted master through the active status rows. A deleted
    -- master without candidates is never selected as a fallback.
    SELECT count(*),min(m.demand_id) INTO deleted_count,deleted_id
      FROM mem_demand_master m WHERE m.brcode=branch AND m.demanddate=due
       AND m.demandmaster_delete IS TRUE AND EXISTS (
        SELECT FROM mem_demand_status s WHERE s.brcode=m.brcode
          AND s.demand_id=m.demand_id AND s.is_active);
    SELECT count(*),min(m.demand_id) INTO live_count,live_id
      FROM mem_demand_master m WHERE m.brcode=branch AND m.demanddate=due
       AND m.demandmaster_delete IS FALSE AND m.voc_status='V' AND m.isdemandupdated;
    audit_table := to_regclass('public.ecs_pre41_office_audit');
    IF deleted_count=0 THEN
        IF audit_table IS NOT NULL THEN
            SELECT count(*) INTO previous_count FROM public.ecs_pre41_office_audit a
              JOIN mem_demand_status s ON s.brcode=a.brcode AND s.id=a.status_id
                AND s.demand_id=a.deleted_demand_id AND s.office_id=a.office_id
              WHERE a.repair_key=case_key AND a.brcode=branch AND a.due_date=due
                AND s.is_active IS FALSE AND a.live_demand_id=live_id
                AND (NOT apply_change OR (a.deleted_demand_id=reviewed_deleted_id
                  AND live_id=reviewed_live_id AND a.status_id=ANY(reviewed_status_ids)));
            IF previous_count=9 AND live_count=1 THEN
                RAISE NOTICE 'Already reconciled. Nine audited statuses remain inactive. No changes.';
                RETURN;
            END IF;
        END IF;
        IF apply_change THEN RAISE EXCEPTION 'No candidates and no matching complete audit'; END IF;
        RAISE NOTICE 'No active candidates. No matching completed audit was verified.';
        RETURN;
    END IF;
    IF deleted_count<>1 OR live_count<>1 OR deleted_id=live_id
       OR (SELECT count(*) FROM mem_demand_master m WHERE m.brcode=branch
            AND m.demanddate=due AND NOT m.demandmaster_delete AND m.voc_status='V')<>1 THEN
        RAISE EXCEPTION 'Unexpected masters: % deleted with candidates, % verified posted',deleted_count,live_count;
    END IF;
    SELECT count(*) FILTER(WHERE s.is_active),count(*) FILTER(WHERE s.is_active IS NOT TRUE),
           array_agg(s.id ORDER BY s.id) FILTER(WHERE s.is_active),
           array_agg(s.office_id ORDER BY s.id) FILTER(WHERE s.is_active)
      INTO target_rows,inactive_rows,ids,office_ids
      FROM mem_demand_status s WHERE s.brcode=branch AND s.demand_id=deleted_id;
    SELECT count(*),count(*) FILTER(WHERE s.is_recovery_saved)
      INTO live_offices,live_saved FROM mem_demand_status s
      WHERE s.brcode=branch AND s.demand_id=live_id AND s.is_active;
    RAISE NOTICE 'Branch %, due %. Deleted demand %, active candidates %, inactive siblings %',
        branch,due,deleted_id,target_rows,inactive_rows;
    RAISE NOTICE 'Sorted status IDs %, corresponding office IDs %',ids,office_ids;
    RAISE NOTICE 'Protected demand %, active offices %, saved recoveries %',live_id,live_offices,live_saved;
    IF target_rows<>9 OR (SELECT count(DISTINCT x) FROM unnest(ids) x)<>9
        OR (SELECT count(DISTINCT x) FROM unnest(office_ids) x)<>9
        OR live_offices<>9 OR live_saved<>3 OR EXISTS(
            SELECT FROM unnest(office_ids) o WHERE NOT EXISTS(
                SELECT FROM mem_demand_status s WHERE s.brcode=branch AND s.demand_id=live_id
                    AND s.is_active AND s.office_id=o))
    THEN RAISE EXCEPTION 'Office population or protected recovery state differs from reviewed case'; END IF;
    IF apply_change AND (reviewed_deleted_id IS DISTINCT FROM deleted_id
        OR reviewed_live_id IS DISTINCT FROM live_id OR reviewed_status_ids IS DISTINCT FROM ids)
    THEN RAISE EXCEPTION 'Reviewed demand or office status IDs changed'; END IF;

    IF EXISTS(SELECT FROM mem_demand_master m WHERE m.brcode=branch AND m.demand_id=deleted_id
        AND (m.isdemandupdated IS NOT FALSE OR m.isrecoveryappropriated IS NOT FALSE
          OR m.isrecoveryupdated IS NOT FALSE OR coalesce(m.recoveryupdatedvoc_id,0) NOT IN (0,zero_id)))
    THEN RAISE EXCEPTION 'Deleted master has posting or recovery evidence'; END IF;
    IF EXISTS(SELECT FROM mem_demand_status s WHERE s.brcode=branch AND s.demand_id=deleted_id
        AND (s.is_appropriated IS NOT FALSE OR s.is_recovery_saved IS NOT FALSE
          OR s.voc_id IS NULL OR s.voc_id NOT IN (0,zero_id)
          OR s.appropriated_by IS NOT NULL OR s.appropriated_on IS NOT NULL))
    THEN RAISE EXCEPTION 'Deleted demand has office appropriation, voucher or recovery evidence'; END IF;
    SELECT count(*) INTO detail_count FROM mem_demand d
      WHERE d.brcode=branch AND d.demand_id=deleted_id;
    IF EXISTS(SELECT FROM mem_demand d WHERE d.brcode=branch AND d.demand_id=deleted_id
        AND (d.is_active IS NOT FALSE OR d.is_appropriated IS NOT FALSE
          OR d.is_recovery_saved IS NOT FALSE OR d.voc_id IS NULL OR d.voc_id NOT IN (0,zero_id)
          OR d.recovery_id IS DISTINCT FROM 0 OR d.total_collection IS DISTINCT FROM 0
          OR d.loan_total_collection IS DISTINCT FROM 0 OR d.deposit_total_collection IS DISTINCT FROM 0
          OR d.debtor_total_collection IS DISTINCT FROM 0 OR d.rd_total_receipt IS DISTINCT FROM 0
          OR d.creditor_collection IS DISTINCT FROM 0 OR d.dueby_total_collection IS DISTINCT FROM 0))
    THEN RAISE EXCEPTION 'Detail is active or carries recovery, collection or voucher evidence'; END IF;
    -- Inspect even voided rows. An earlier reversal needs independent review.
    -- Legacy mem_trn and voucher headers have no demand FK. Do not guess links
    -- by date or narration. Review those records separately before applying.
    IF EXISTS(SELECT FROM loan_trn WHERE brcode=branch AND demand_id=deleted_id)
       OR EXISTS(SELECT FROM deposit_trn WHERE brcode=branch AND demand_id=deleted_id)
       OR EXISTS(SELECT FROM termdeposit_trn WHERE brcode=branch AND demand_id=deleted_id)
    THEN RAISE EXCEPTION 'Ledger history references the deleted demand'; END IF;
    IF audit_table IS NOT NULL THEN
        IF EXISTS(SELECT FROM public.ecs_pre41_office_audit WHERE repair_key=case_key) THEN
            RAISE EXCEPTION 'Previous reconciliation exists but candidates are active. Investigate first';
        END IF;
    END IF;
    RAISE NOTICE 'Candidate checks passed. Inactive detail count %',detail_count;
    IF NOT apply_change THEN
        RAISE NOTICE 'PREVIEW ONLY. No changes. Review the candidate IDs and supporting records before apply.';
        RETURN;
    END IF;

    -- Save every non-target status, including other branches, for comparison.
    SELECT jsonb_agg(to_jsonb(s) ORDER BY s.id) INTO before_other FROM mem_demand_status s
      WHERE NOT (s.brcode IS NOT DISTINCT FROM branch AND s.id=ANY(ids));
    SELECT jsonb_agg(to_jsonb(m) ORDER BY m.demand_id) INTO before_masters FROM mem_demand_master m
      WHERE m.brcode=branch AND m.demanddate=due;
    SELECT jsonb_agg(to_jsonb(s) ORDER BY s.id) INTO before_candidates FROM mem_demand_status s
      WHERE s.brcode=branch AND s.demand_id=deleted_id AND s.id=ANY(ids);
    -- Keep the audit outside the installer's reserved ecs41_ namespace.
    CREATE TABLE IF NOT EXISTS public.ecs_pre41_office_audit (
        repair_key text NOT NULL, brcode varchar(11) NOT NULL, due_date date NOT NULL,
        deleted_demand_id numeric NOT NULL, live_demand_id numeric NOT NULL,
        status_id numeric NOT NULL, office_id numeric NOT NULL,
        previous_row jsonb NOT NULL, resulting_row jsonb NOT NULL,
        changed_at timestamp with time zone NOT NULL DEFAULT transaction_timestamp(),
        changed_by text NOT NULL DEFAULT session_user, review_ref text NOT NULL,
        PRIMARY KEY(repair_key,brcode,status_id),
        CHECK(deleted_demand_id<>live_demand_id),
        CHECK(previous_row->'is_active'='true'::jsonb AND resulting_row->'is_active'='false'::jsonb
          AND (previous_row-'is_active')=(resulting_row-'is_active'))
    );
    REVOKE ALL ON public.ecs_pre41_office_audit FROM PUBLIC;
    UPDATE public.mem_demand_status s SET is_active=false
      WHERE s.brcode=branch AND s.demand_id=deleted_id AND s.id=ANY(ids)
        AND s.is_active AND NOT s.is_appropriated AND NOT s.is_recovery_saved
        AND s.voc_id IN (0,zero_id);
    GET DIAGNOSTICS changed = ROW_COUNT;
    IF changed<>9 THEN RAISE EXCEPTION 'Expected 9 status changes, got %',changed; END IF;

    INSERT INTO public.ecs_pre41_office_audit
        (repair_key,brcode,due_date,deleted_demand_id,live_demand_id,status_id,office_id,
         previous_row,resulting_row,review_ref)
      SELECT case_key,branch,due,deleted_id,live_id,s.id,s.office_id,b.row_image,to_jsonb(s),change_reference
        FROM jsonb_array_elements(before_candidates) AS b(row_image)
        JOIN mem_demand_status s ON s.id=(b.row_image->>'id')::numeric
       WHERE s.brcode=branch AND s.demand_id=deleted_id AND s.is_active IS FALSE
         AND (b.row_image-'is_active')=(to_jsonb(s)-'is_active');
    GET DIAGNOSTICS changed = ROW_COUNT;
    IF changed<>9 OR EXISTS(SELECT FROM mem_demand_status s WHERE s.brcode=branch
        AND s.demand_id=deleted_id AND s.is_active)
       OR before_other IS DISTINCT FROM (SELECT jsonb_agg(to_jsonb(s) ORDER BY s.id)
          FROM mem_demand_status s WHERE NOT (s.brcode IS NOT DISTINCT FROM branch AND s.id=ANY(ids)))
       OR before_masters IS DISTINCT FROM (SELECT jsonb_agg(to_jsonb(m) ORDER BY m.demand_id)
          FROM mem_demand_master m WHERE m.brcode=branch AND m.demanddate=due)
    THEN RAISE EXCEPTION 'Post-check failed. Roll back this transaction'; END IF;
    RAISE NOTICE 'Deactivated and audited nine statuses. Protected demand % unchanged.',live_id;
END $reconcile$;
COMMIT;

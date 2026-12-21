-- Run with psql -X -f in a dedicated session. See month-end-demand-deployment.md.
-- The only persistent operation is inserting missing approved mappings in apply mode.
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
SELECT :'mode' = 'preview' AS preview, :'mode' = 'apply' AS do_apply \gset
BEGIN;
\if :preview
  SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY;
\endif
SET LOCAL search_path = pg_catalog, public, pg_temp;
SET LOCAL extra_float_digits = 3;
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '90s';
SET LOCAL client_min_messages = notice;
SET LOCAL row_security = off;
SELECT current_database(), inet_server_addr(), inet_server_port(),
       set_config('deployment.mode', :'mode', true) AS mode,
       set_config('deployment.expected_db', :'expected_db', true) AS expected_db,
       set_config('deployment.confirmed', (:'confirm' = 'INSERT_FOUR_MAPPINGS')::text, true) AS confirmed;

DO $guard$
DECLARE
    m text := current_setting('deployment.mode');
    db text := current_setting('deployment.expected_db');
    rel text;
BEGIN
    IF m NOT IN ('preview','rehearse','apply') OR
       ((db <> '' OR m <> 'preview') AND db <> current_database()) THEN
        RAISE EXCEPTION 'Invalid mode or wrong expected_db for %', current_database();
    END IF;
    IF m = 'apply' AND NOT current_setting('deployment.confirmed')::boolean THEN
        RAISE EXCEPTION 'Missing explicit mapping approval';
    END IF;
    IF m = 'rehearse' AND lower(current_database()) = 'ecs' THEN
        RAISE EXCEPTION 'Rehearse only on a separately named clone';
    END IF;
    IF current_setting('server_version_num')::int < 140000 THEN
        RAISE EXCEPTION 'PostgreSQL 14+ required';
    END IF;
    FOREACH rel IN ARRAY ARRAY['gen_bank_name','fin_ledger','fin_ledger_grp','fin_ledger_fnl',
        'map_suspenseaccounts','mem_collection_priority','business_day','mem_demand_master',
        'mem_demand','mem_demand_status','mem_trn','deposit_trn','loan_trn','termdeposit_trn',
        'ecs_recovery_receipt_ledgers','ecs41_install','ecs41_catalog','ecs41_cutover']
    LOOP
        IF to_regclass('public.' || rel) IS NULL THEN
            RAISE EXCEPTION 'Missing public.%. Review schema prerequisites before deployment', rel;
        END IF;
    END LOOP;
    IF m <> 'preview' THEN
        LOCK TABLE public.gen_bank_name, public.ecs41_cutover, public.fin_ledger,
            public.fin_ledger_grp, public.fin_ledger_fnl, public.mem_collection_priority IN SHARE MODE;
        LOCK TABLE public.map_suspenseaccounts IN SHARE ROW EXCLUSIVE MODE;
    END IF;
    IF (SELECT count(*) FROM public.ecs41_install) <> 1 OR NOT EXISTS (
        SELECT FROM public.ecs41_install i CROSS JOIN public.ecs41_catalog c
        WHERE i.revision='41a.2' AND i.catalog_snapshot=c.snapshot
    ) OR NOT EXISTS (
        SELECT FROM pg_attribute WHERE attrelid='public.mem_trn'::regclass
        AND attname='demand_amt' AND NOT attisdropped AND format_type(atttypid,atttypmod)='numeric(18,2)'
    ) THEN
        RAISE EXCEPTION 'Verify 41a.2 receipt, catalog drift and mem_trn.demand_amt';
    END IF;
    IF EXISTS (SELECT FROM public.ecs41_cutover WHERE enabled IS DISTINCT FROM false) THEN
        RAISE EXCEPTION 'Daily interest enabled or indeterminate. Stop and review';
    END IF;
    IF EXISTS (SELECT FROM public.gen_bank_name WHERE bank_type=3
               AND (brcode IS NULL OR brcode NOT IN ('11005','1429'))) THEN
        RAISE EXCEPTION 'Unreviewed ECS branch in application scope';
    END IF;
END
$guard$;

-- Operational observations only. A closed day or pending recovery is not a mapping error.
SELECT b.brcode, b.is_onboarding_complete,
       (SELECT count(*) FROM public.business_day d WHERE d.brcode=b.brcode
        AND NOT d.calendar_delete AND d.calendar_status='B') AS open_days,
       m.demand_id, m.demanddate, m.nextdemanddate, m.isdemandupdated, m.isrecoveryupdated,
       (SELECT count(*) FROM public.mem_demand_status s WHERE s.brcode=b.brcode
        AND s.demand_id=m.demand_id AND s.is_active AND s.is_recovery_saved IS NOT TRUE) AS latest_unsaved_offices
FROM public.gen_bank_name b LEFT JOIN LATERAL (
    SELECT * FROM public.mem_demand_master x WHERE x.brcode=b.brcode
        AND NOT x.demandmaster_delete AND x.voc_status='V'
    ORDER BY x.demanddate DESC, x.demand_id DESC LIMIT 1
) m ON true WHERE b.bank_type=3 ORDER BY b.brcode;

DO $map$
DECLARE
    t record;
    pass int;
    writing boolean := current_setting('deployment.mode') <> 'preview';
    missing int := 0;
    added int := 0;
    n int;
BEGIN
    -- Validate the whole manifest before the first insert, then verify the result.
    FOR pass IN 1..3 LOOP
        FOR t IN SELECT * FROM (VALUES
            ('11005',110050000018::numeric,1,'SUNDRY DR GENERAL'),
            ('11005',110050000040,2,'SUNDRY CR EXCESS RECOVERY'),
            ('1429',14290000018,1,'SUNDRY DEBTOR GENERAL'),
            ('1429',14290000040,2,'SUNDRY CR EXCESS RECOVERY')
        ) AS plan(branch,ledger,kind,label)
        LOOP
            IF pass=1 THEN
                IF (SELECT count(*) FROM public.gen_bank_name WHERE brcode=t.branch AND bank_type=3) <> 1
                   OR (SELECT count(*) FROM public.fin_ledger l
                       JOIN public.fin_ledger_grp g USING(brcode,grp_id)
                       JOIN public.fin_ledger_fnl f USING(fnl_id)
                       WHERE l.brcode=t.branch AND l.led_id=t.ledger AND btrim(l.led_name)=t.label
                       AND NOT l.led_delete AND NOT g.grp_delete AND g.fnl_id=t.kind) <> 1 THEN
                    RAISE EXCEPTION 'Check branch, live ledger, name and group for % / %',t.branch,t.ledger;
                END IF;
                -- DBD follows DBY in 1429. EcsDemandAppropriator does not allocate to DBD.
                IF t.kind=2 AND (
                    SELECT count(*) FILTER (WHERE upper(btrim(prioritytype))='DBY')=1
                       AND count(*) FILTER (WHERE upper(btrim(prioritytype))='DBY' AND priorityled_id=t.ledger
                                            AND priorityno IS NOT NULL)=1
                       AND count(*) FILTER (WHERE priorityno IS NULL)=0
                       AND max(priorityno) FILTER (WHERE upper(btrim(prioritytype))='DBY') >
                           max(priorityno) FILTER (WHERE coalesce(upper(btrim(prioritytype)),'') NOT IN ('DBY','DBD'))
                    FROM public.mem_collection_priority WHERE brcode=t.branch AND is_active
                ) IS NOT TRUE THEN
                    RAISE EXCEPTION 'Require one DBY after all allocation heads for % / %',t.branch,t.ledger;
                END IF;
                IF t.kind=1 AND (SELECT count(*) FROM public.mem_collection_priority
                    WHERE brcode=t.branch AND is_active AND upper(btrim(prioritytype))='DTO'
                    AND coalesce(priorityled_id,0) IN (0,t.branch::numeric*10000000,t.ledger)) <> 1 THEN
                    RAISE EXCEPTION 'Require one applicable active DTO for % / %',t.branch,t.ledger;
                END IF;
            END IF;
            SELECT count(*) INTO n FROM public.map_suspenseaccounts WHERE led_id=t.ledger;
            IF n=1 AND EXISTS (SELECT FROM public.map_suspenseaccounts WHERE led_id=t.ledger
                AND brcode=t.branch AND btrim(led_name)=t.label AND sus_type=t.kind
                AND intcalc_application=0 AND intled_id=0) THEN
                IF pass=1 THEN RAISE NOTICE '% / % already correct',t.branch,t.ledger; END IF;
            ELSIF n<>0 OR pass=3 THEN
                RAISE EXCEPTION 'Conflicting, duplicate or unverified mapping % / %',t.branch,t.ledger;
            ELSIF pass=1 THEN
                missing := missing+1;
                RAISE NOTICE '% / % would insert % type %',t.branch,t.ledger,t.label,t.kind;
            ELSE
                INSERT INTO public.map_suspenseaccounts
                    (brcode,led_id,led_name,sus_type,intcalc_application,intled_id)
                SELECT brcode,led_id,led_name,t.kind,0,0 FROM public.fin_ledger
                WHERE brcode=t.branch AND led_id=t.ledger AND NOT led_delete;
                GET DIAGNOSTICS n = ROW_COUNT;
                IF n<>1 THEN RAISE EXCEPTION 'Unexpected insert count for %',t.ledger; END IF;
                added := added+n;
            END IF;
        END LOOP;
        EXIT WHEN NOT writing;
    END LOOP;
    IF (writing AND added<>missing) OR EXISTS (
        SELECT FROM public.ecs41_cutover WHERE enabled IS DISTINCT FROM false
    ) THEN RAISE EXCEPTION 'Post-check failed'; END IF;
    RAISE NOTICE 'Daily interest disabled. Existing %, missing %, inserted in transaction %',4-missing,missing,added;
END
$map$;
\if :do_apply
  COMMIT;
\else
  ROLLBACK;
\endif

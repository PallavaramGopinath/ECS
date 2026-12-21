-- ECS 1429 month-end prerequisites. Fresh install only. PostgreSQL 14+, psql -X -f.
-- Standalone release snapshot. No include files, grants, activation, menu changes,
-- recovery repairs, suspense configuration or business postings. See companion .md.
-- Schema, historical precision inventory and mem_trn conversion span the database.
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
SET LOCAL lock_timeout = '5s';
SET LOCAL statement_timeout = '30min';
SET LOCAL extra_float_digits = 3;
SET LOCAL row_security = off;
SET LOCAL client_min_messages = notice;
SELECT current_database(),inet_server_addr(),inet_server_port(),current_setting('transaction_read_only') AS read_only,
       set_config('prereq.mode', :'mode', true) AS mode,
       set_config('prereq.expected_db', :'expected_db', true) AS expected_db,
       set_config('prereq.approved', (:'confirm'='ECS_1429_SHARED_SCHEMA')::text, true) AS approved;

DO $scope$
DECLARE
    m text := current_setting('prereq.mode');
    db text := current_setting('prereq.expected_db');
    rel text;
BEGIN
    IF m NOT IN ('preview','rehearse','apply') OR
       ((db<>'' OR m<>'preview') AND db<>current_database()) THEN
        RAISE EXCEPTION 'Invalid mode or expected_db mismatch';
    END IF;
    IF m='apply' AND (db<>'ECS' OR NOT current_setting('prereq.approved')::boolean) THEN
        RAISE EXCEPTION 'Apply requires the exact ECS database and explicit shared-schema confirmation';
    END IF;
    IF m='rehearse' AND lower(db)='ecs' THEN
        RAISE EXCEPTION 'Use a separately named isolated restore for rehearsal';
    END IF;
    IF current_setting('server_version_num')::int<140000 THEN
        RAISE EXCEPTION 'PostgreSQL 14 or newer required';
    END IF;
    IF m<>'preview' THEN
        PERFORM pg_advisory_xact_lock(hashtextextended('ECS:install:41a',0));
        LOCK TABLE public.gen_bank_name IN SHARE MODE;
    END IF;
    IF (SELECT count(*) FROM public.gen_bank_name WHERE brcode='1429')<>1
       OR NOT EXISTS (SELECT FROM public.gen_bank_name WHERE brcode='1429' AND bank_type=3)
       OR EXISTS (SELECT FROM public.gen_bank_name WHERE bank_type=3 AND
                  (brcode IS NULL OR brcode NOT IN ('11005','1429'))) THEN
        RAISE EXCEPTION 'Unexpected ECS scope or missing/ambiguous branch 1429';
    END IF;
    IF to_regclass('public.ecs41_cutover') IS NOT NULL THEN
        IF EXISTS (SELECT FROM public.ecs41_cutover WHERE enabled IS DISTINCT FROM false) THEN
            RAISE EXCEPTION 'Daily interest enabled or unknown. No changes permitted';
        END IF;
    END IF;
    IF to_regclass('public.ecs41_install') IS NOT NULL THEN
        RAISE EXCEPTION 'Installation receipt exists. Use deployment preview to verify it. Do not reinstall';
    END IF;
    -- The reviewed production baseline lacks all four tables. Never adopt partial DDL.
    FOREACH rel IN ARRAY ARRAY['ecs_recovery_receipt_ledgers','ecs_td_schedule','ecs_td_rule','ecs_td_viewer']
    LOOP
        IF to_regclass('public.'||rel) IS NOT NULL THEN
            RAISE EXCEPTION 'Unexpected existing public.%. Review baseline before installing',rel;
        END IF;
    END LOOP;
    IF EXISTS (SELECT FROM pg_class WHERE relnamespace='public'::regnamespace AND
        (relname ~ '^ecs41_' OR relname IN ('ecs_interest_coverage','ecs_interest_event',
         'ecs_interest_allocation','ecs_day_end_summary')))
       OR EXISTS (SELECT FROM pg_proc WHERE pronamespace='public'::regnamespace AND proname ~ '^ecs41_')
       OR EXISTS (SELECT FROM pg_type WHERE typnamespace='public'::regnamespace AND typname ~ '^ecs41_')
       OR EXISTS (SELECT FROM pg_attribute WHERE attrelid IN ('public.mem_demand_master'::regclass,
          'public.mem_demand'::regclass,'public.mem_demand_status'::regclass)
          AND NOT attisdropped AND attname ~ '^ecs41_') THEN
        RAISE EXCEPTION 'Partial or conflicting 41a objects. Review before installation';
    END IF;
    IF NOT EXISTS (SELECT FROM pg_attribute WHERE attrelid='public.mem_trn'::regclass
        AND attname='demand_amt' AND NOT attisdropped AND attgenerated='' AND attidentity=''
        AND atttypid='integer'::regtype) THEN
        RAISE EXCEPTION 'Expected the reviewed integer mem_trn.demand_amt baseline';
    END IF;
    IF EXISTS (SELECT FROM pg_depend d JOIN pg_attribute a
        ON a.attrelid=d.refobjid AND a.attnum=d.refobjsubid
        WHERE d.refobjid='public.mem_trn'::regclass AND a.attname='demand_amt'
        AND d.classid='pg_rewrite'::regclass) THEN
        RAISE EXCEPTION 'Resolve dependent views or rules before conversion';
    END IF;
    PERFORM appropriated_by,appropriated_on,rejected_by,reject_reason FROM public.mem_demand_status LIMIT 0;
    PERFORM brcode,yr_id,calendar_date,calendar_delete,calendar_status FROM public.business_day LIMIT 0;
    PERFORM demand_id FROM public.loan_trn LIMIT 0;
    PERFORM demand_id FROM public.deposit_trn LIMIT 0;
    PERFORM demand_id FROM public.termdeposit_trn LIMIT 0;
END
$scope$;

SELECT brcode,bank_type FROM public.gen_bank_name ORDER BY brcode;
SELECT pg_size_pretty(pg_total_relation_size('public.mem_trn')) AS member_table_with_indexes,
       count(*) AS member_rows,count(demand_amt) AS nonnull_amounts,
       min(demand_amt) AS smallest,max(demand_amt) AS largest,
       sum(demand_amt::numeric) AS total_before
FROM public.mem_trn;
-- Informational only. Never repair prior office statuses in this migration.
SELECT s.demand_id,count(*) AS orphan_active_offices
FROM public.mem_demand_status s WHERE s.brcode='1429' AND s.is_active
AND NOT EXISTS (SELECT FROM public.mem_demand_master m WHERE m.brcode=s.brcode
    AND m.demand_id=s.demand_id AND NOT m.demandmaster_delete AND m.voc_status='V')
GROUP BY s.demand_id ORDER BY s.demand_id;

\if :preview
  ROLLBACK;
  \echo 'Read-only baseline checks complete. DDL and conversion were skipped.'
\else
-- Schema only from specs 34 and 36. Reject collisions even after preflight.
-- Source 34-recovery-appropriation.sql SHA256 e9719cda0ff83e1c886376e02671ffebdafe7de35b43c94c26ecc5e33499d3b2
CREATE TABLE public.ecs_recovery_receipt_ledgers (
    brcode text NOT NULL,
    voc_id numeric NOT NULL,
    receipt_kind text NOT NULL CHECK (receipt_kind IN ('L', 'D', 'R')),
    trn_id numeric NOT NULL,
    principal_led_id numeric NOT NULL,
    interest_led_id numeric NOT NULL,
    penal_led_id numeric NOT NULL,
    PRIMARY KEY (brcode, voc_id, receipt_kind, trn_id)
);
-- Source 36-deposit-interest-calculation.sql SHA256 d1eb91d7b9f7dacbefb5ad2101489226c47257806cc5ede9361bd402eed4470a
CREATE TABLE public.ecs_td_schedule (
    brcode varchar(11) NOT NULL, yr_id numeric NOT NULL, usr_id numeric NOT NULL,
    businessdate date NOT NULL, payload text NOT NULL,
    PRIMARY KEY (brcode,yr_id), UNIQUE (brcode,businessdate),
    CHECK (extract(month from businessdate)=3)
);
CREATE TABLE public.ecs_td_rule (
    brcode varchar(11) NOT NULL, td_id numeric NOT NULL,
    method text NOT NULL CHECK (method IN ('legacy','monthly-v2','contract','review')),
    nextuncounted date, reconciledthroughid numeric,
    PRIMARY KEY (brcode,td_id),
    CHECK ((nextuncounted IS NULL) = (reconciledthroughid IS NULL))
);
-- Makers have no access until a branch administrator grants a row here.
CREATE TABLE public.ecs_td_viewer (
    brcode varchar(11) NOT NULL, usr_id numeric NOT NULL, PRIMARY KEY (brcode,usr_id)
);
-- Source 41a-day-end-interest-and-demand-technical.sql SHA256 a7957fbc3ef1bc49592bf660cfbde5a9b3154871f8750b18b1e87710111363fd
DO $install$
DECLARE
    branch_count integer;
    source_type text;
    history_table text;
    bad bigint;
BEGIN
    IF current_setting('server_version_num')::integer < 140000 THEN
        RAISE EXCEPTION '41a requires PostgreSQL 14 or newer';
    END IF;
    SELECT count(*) INTO branch_count FROM gen_bank_name WHERE bank_type=3;
    IF branch_count = 0 OR EXISTS (
        SELECT 1 FROM gen_bank_name WHERE bank_type=3
        AND (brcode IS NULL OR brcode !~ '^[0-9]{4,5}$')
    ) OR EXISTS (
        SELECT brcode FROM gen_bank_name GROUP BY brcode
        HAVING bool_or(bank_type=3) AND count(*)>1
    ) THEN
        RAISE EXCEPTION '41a requires unambiguous ECS branches with four or five digit codes';
    END IF;
    IF to_regclass('public.ecs41_install') IS NOT NULL THEN
        IF NOT EXISTS (SELECT FROM public.ecs41_install WHERE revision='41a.2') THEN
            RAISE EXCEPTION 'Unexpected 41a installation receipt';
        END IF;
        RETURN;
    END IF;
    -- Never adopt an unrelated or partially installed schema.
    IF EXISTS (SELECT FROM pg_class WHERE relnamespace='public'::regnamespace
               AND (relname ~ '^ecs41_' OR relname IN
                    ('ecs_interest_coverage','ecs_interest_event','ecs_interest_allocation','ecs_day_end_summary')))
       OR EXISTS (SELECT FROM pg_proc WHERE pronamespace='public'::regnamespace AND proname ~ '^ecs41_')
    THEN RAISE EXCEPTION '41a object collision without installation receipt'; END IF;

    LOCK TABLE public.mem_trn, public.mem_demand_master, public.mem_demand,
        public.mem_demand_status, public.ecs_td_schedule IN ACCESS EXCLUSIVE MODE;
    LOCK TABLE public.loan_trn, public.deposit_trn, public.termdeposit_trn,
        public.gen_bank_name, public.ecs_td_rule IN SHARE MODE;
    -- Require the existing schedule key and spec 13a columns. Missing columns
    -- referenced by indexes, validation views and ledger checks also abort DDL.
    PERFORM s.appropriated_by,s.appropriated_on,s.rejected_by,s.reject_reason
        FROM mem_demand_status s LIMIT 0;
    PERFORM brcode,yr_id,calendar_date,calendar_delete,calendar_status FROM business_day LIMIT 0;
    PERFORM brcode,yr_id,businessdate,payload FROM ecs_td_schedule LIMIT 0;
    SELECT format_type(atttypid,atttypmod) INTO source_type FROM pg_attribute
        WHERE attrelid='public.mem_trn'::regclass AND attname='demand_amt'
        AND NOT attisdropped AND attgenerated='' AND attidentity='';
    IF source_type IS NULL OR source_type !~ '^(smallint|integer|bigint|numeric(\([0-9]+,[0-9]+\))?)$' THEN
        RAISE EXCEPTION 'Review mem_trn.demand_amt type % before conversion',source_type;
    END IF;
    IF EXISTS (SELECT FROM pg_attribute WHERE attrelid='public.mem_trn'::regclass
        AND attname='demand_amt' AND atttypid='numeric'::regtype AND atttypmod>=0
        AND ((atttypmod-4)>>16) - ((atttypmod-4)&65535) > 16)
    THEN RAISE EXCEPTION 'Refusing to reduce demand_amt integer capacity'; END IF;
    SELECT count(*) INTO bad FROM mem_trn WHERE demand_amt IS NOT NULL AND
        (abs(demand_amt::numeric)>=10000000000000000 OR demand_amt::numeric<>trunc(demand_amt::numeric,2));
    IF bad>0 THEN RAISE EXCEPTION '% demand amounts cannot be preserved exactly',bad; END IF;
    -- Compare every key and value (including NULLs and multiplicities) both ways.
    CREATE TEMP TABLE ecs41_before ON COMMIT DROP AS
        SELECT brcode,mem_trn_id,demand_amt::numeric AS amt,pmt_amt,rpt_amt FROM mem_trn;
    IF source_type <>'numeric(18,2)' AND EXISTS (
        SELECT FROM pg_depend d JOIN pg_attribute a ON a.attrelid=d.refobjid AND a.attnum=d.refobjsubid
        WHERE d.refobjid='public.mem_trn'::regclass AND a.attname='demand_amt'
          AND d.classid='pg_rewrite'::regclass
    ) THEN RAISE EXCEPTION 'Review views/rules depending on mem_trn.demand_amt. Nothing dropped.'; END IF;
    IF source_type <> 'numeric(18,2)' THEN
        ALTER TABLE public.mem_trn ALTER COLUMN demand_amt TYPE numeric(18,2)
            USING demand_amt::numeric(18,2);
    END IF;
    IF EXISTS (
        (SELECT * FROM pg_temp.ecs41_before EXCEPT ALL
         SELECT brcode,mem_trn_id,demand_amt,pmt_amt,rpt_amt FROM mem_trn)
        UNION ALL
        (SELECT brcode,mem_trn_id,demand_amt,pmt_amt,rpt_amt FROM mem_trn
         EXCEPT ALL SELECT * FROM pg_temp.ecs41_before)
    ) THEN RAISE EXCEPTION 'Member ledger conversion changed data'; END IF;

    -- New amounts reject extra precision rather than implicitly rounding a typmod.
    CREATE DOMAIN public.ecs41_money AS numeric CHECK
        (abs(VALUE)<10000000000000000 AND VALUE=trunc(VALUE,2));
    CREATE TABLE public.ecs41_cutover (
        brcode varchar(11) PRIMARY KEY CHECK (brcode ~ '^[0-9]{4,5}$'),
        cutover_date date NOT NULL CHECK (isfinite(cutover_date)),
        enabled boolean NOT NULL DEFAULT false,
        expected_heads bigint CHECK (expected_heads>=0),
        reviewed_by numeric, reviewed_at timestamp, evidence jsonb,
        CHECK (NOT enabled OR (reviewed_by IS NOT NULL AND reviewed_at IS NOT NULL
            AND expected_heads IS NOT NULL AND evidence IS NOT NULL
            AND jsonb_typeof(evidence)='object' AND evidence ?& ARRAY[
            'inventory','ledger_reconciliation','scheme_rules','mappings','shadow_close',
            'calendar','prior_recovery','writer_cutover','backup','signoff']))
    );
    -- The branch enrolment is explicit. All new interest tables reference it.
    -- One head per account. For D account_id = deposit_id AND member_id = mem_id.
    CREATE TABLE public.ecs_interest_coverage (
        brcode varchar(11) NOT NULL REFERENCES public.ecs41_cutover,
        stream_id bigint GENERATED ALWAYS AS IDENTITY,
        product text NOT NULL CHECK (product IN ('LOAN','D','FD','CC','RD','OTHER')),
        account_id numeric NOT NULL, member_id numeric NOT NULL,
        head text NOT NULL CHECK (head IN ('ordinary','penal')),
        direction text NOT NULL CHECK (direction IN ('payable','receivable')),
        opening_date date NOT NULL, first_uncovered date NOT NULL, anchor_date date NOT NULL,
        exact_accumulated numeric NOT NULL CHECK (abs(exact_accumulated)<'Infinity'::numeric),
        posted_target ecs41_money NOT NULL, opening_unpaid ecs41_money NOT NULL CHECK(opening_unpaid>=0),
        opening_due ecs41_money NOT NULL CHECK(opening_due BETWEEN 0 AND opening_unpaid),
        inputs jsonb NOT NULL CHECK (jsonb_typeof(inputs)='object' AND inputs<>'{}'::jsonb),
        rule_version text NOT NULL, version bigint NOT NULL DEFAULT 0 CHECK (version>=0),
        reconciled_by numeric, reconciled_at timestamp,
        PRIMARY KEY(brcode,stream_id),
        UNIQUE(stream_id), UNIQUE(brcode,product,member_id,account_id,head),
        CHECK (isfinite(opening_date) AND isfinite(first_uncovered) AND isfinite(anchor_date)
               AND first_uncovered>=opening_date AND anchor_date<=first_uncovered),
        CHECK ((reconciled_by IS NULL)=(reconciled_at IS NULL)),
        CHECK (direction='receivable' OR (product<>'LOAN' AND head<>'penal'))
    );
    CREATE UNIQUE INDEX ecs41_account_head ON public.ecs_interest_coverage
        (brcode,product,account_id,head) WHERE product IN ('LOAN','FD','CC','RD');
    CREATE TABLE public.ecs_interest_event (
        brcode varchar(11) NOT NULL, stream_id bigint NOT NULL,
        event_id bigint GENERATED ALWAYS AS IDENTITY,
        kind text NOT NULL CHECK (kind IN ('opening','earning','checkpoint','correction')),
        businessdate date NOT NULL, yr_id numeric NOT NULL, usr_id numeric NOT NULL,
        period_start date NOT NULL, period_end date NOT NULL, anchor_date date NOT NULL,
        due_date date, overdue_date date, rule_version text NOT NULL,
        source text NOT NULL, source_ref text NOT NULL, inputs jsonb NOT NULL,
        amount ecs41_money NOT NULL, exact_target numeric NOT NULL CHECK(abs(exact_target)<'Infinity'::numeric),
        posted_target ecs41_money NOT NULL,
        ledger_type text, ledger_id numeric, head text NOT NULL,
        corrects bigint, reason text, approved_by numeric,
        PRIMARY KEY(brcode,event_id), UNIQUE(brcode,stream_id,event_id),
        UNIQUE(brcode,stream_id,source,source_ref,kind),
        UNIQUE(brcode,ledger_type,ledger_id,head),
        FOREIGN KEY(brcode,stream_id) REFERENCES public.ecs_interest_coverage,
        FOREIGN KEY(brcode,stream_id,corrects) REFERENCES public.ecs_interest_event(brcode,stream_id,event_id),
        CHECK (isfinite(period_start) AND isfinite(period_end) AND period_start<period_end
               AND anchor_date<=period_start AND isfinite(businessdate)),
        CHECK (overdue_date IS NULL OR (due_date IS NOT NULL AND overdue_date>=due_date)),
        CHECK (head IN ('ordinary','penal') AND jsonb_typeof(inputs)='object' AND inputs<>'{}'::jsonb),
        CHECK (kind<>'opening' OR source='legacy'),
        CHECK (source<>'day_end' OR kind<>'opening'),
        CHECK ((kind IN ('earning','correction') AND ledger_type IS NOT NULL AND ledger_id IS NOT NULL)
            OR (kind IN ('checkpoint','opening') AND ledger_type IS NULL AND ledger_id IS NULL)),
        CHECK ((kind='checkpoint' AND amount=0) OR (kind IN ('opening','earning') AND amount>0)
               OR (kind='correction' AND amount<>0)),
        CHECK ((kind='correction' AND corrects IS NOT NULL AND corrects<>event_id
               AND nullif(btrim(reason),'') IS NOT NULL AND approved_by IS NOT NULL AND approved_by<>usr_id)
            OR (kind<>'correction' AND corrects IS NULL)),
        -- stream_id is globally generated. Native range GiST avoids installing extensions.
        EXCLUDE USING gist (int8range(stream_id,stream_id,'[]') WITH &&,
                            daterange(period_start,period_end,'[)') WITH &&)
            WHERE (kind IN ('earning','checkpoint'))
    );
    CREATE INDEX ecs41_event_date ON public.ecs_interest_event(brcode,stream_id,businessdate);
    CREATE INDEX ecs41_event_close ON public.ecs_interest_event(brcode,businessdate,kind);
    CREATE INDEX ecs41_event_due ON public.ecs_interest_event(brcode,due_date,overdue_date);

    -- Force PostgreSQL's shortest round-trip float representation even for
    -- clients with extra_float_digits <= 0. No rounding in the new write path.
    CREATE FUNCTION public.ecs41_decimal(v double precision) RETURNS numeric
    LANGUAGE sql IMMUTABLE STRICT SET extra_float_digits=3
    AS $decimal$ SELECT v::text::numeric $decimal$;

    -- Nullable opt-in columns leave all historical and non-ECS records unmarked.
    ALTER TABLE public.mem_demand_master
        ADD COLUMN ecs41_origin text CHECK(ecs41_origin IN ('preliminary','final')),
        ADD COLUMN ecs41_version bigint, ADD COLUMN ecs41_replaces numeric,
        ADD COLUMN ecs41_reason text, ADD COLUMN ecs41_changed_at timestamp,
        ADD COLUMN ecs41_changed_by numeric,
        ADD CONSTRAINT ecs41_master_fields CHECK(ecs41_origin IS NULL OR
          (brcode IS NOT NULL AND demand_id IS NOT NULL AND demanddate IS NOT NULL
           AND demandcalculationdate IS NOT NULL AND ecs41_version IS NOT NULL AND ecs41_version>0
           AND ecs41_changed_at IS NOT NULL AND ecs41_changed_by IS NOT NULL
           AND (ecs41_replaces IS NULL OR (ecs41_replaces<>demand_id AND ecs41_reason IS NOT NULL))
           AND demandmaster_delete IS NOT NULL AND voc_status IS NOT NULL AND isdemandupdated IS NOT NULL
           AND (ecs41_origin='final' OR (isdemandupdated IS FALSE AND isrecoveryupdated IS FALSE
                AND isrecoveryappropriated IS FALSE)))) NOT VALID;
    ALTER TABLE public.mem_demand ADD COLUMN ecs41_version bigint,
        ADD COLUMN ecs41_debtor_total ecs41_money,
        ADD CONSTRAINT ecs41_detail_fields CHECK(ecs41_version IS NULL OR
            (brcode IS NOT NULL AND demand_id IS NOT NULL AND mem_id IS NOT NULL
             AND demand_type IS NOT NULL AND ecs41_version>0 AND
             CASE demand_type WHEN 'L' THEN loan_id IS NOT NULL WHEN 'D' THEN deposit_id IS NOT NULL
             WHEN 'R' THEN td_id IS NOT NULL WHEN 'S' THEN debtor_led_id IS NOT NULL
                 AND ecs41_debtor_total IS NOT NULL AND ecs41_debtor_total>0
                 AND debtor_total IS NOT NULL AND public.ecs41_decimal(debtor_total)=ecs41_debtor_total
             ELSE true END)) NOT VALID;
    ALTER TABLE public.mem_demand ADD CONSTRAINT ecs41_exact_total CHECK (
        ecs41_version IS NULL OR demand_type NOT IN ('L','D','R','S') OR
        (total_demand IS NOT NULL AND public.ecs41_decimal(total_demand)>=0
         AND public.ecs41_decimal(total_demand)<10000000000000000
         AND public.ecs41_decimal(total_demand)=trunc(public.ecs41_decimal(total_demand),2))
    ) NOT VALID;
    ALTER TABLE public.mem_demand_status ADD COLUMN ecs41_version bigint,
        ADD CONSTRAINT ecs41_status_fields CHECK(ecs41_version IS NULL OR
            (brcode IS NOT NULL AND demand_id IS NOT NULL AND office_id IS NOT NULL AND ecs41_version>0)) NOT VALID;
    ALTER TABLE public.ecs_td_schedule ADD COLUMN ecs41_schema_version integer CHECK(ecs41_schema_version>0);
    CREATE UNIQUE INDEX ecs41_live_due ON public.mem_demand_master(brcode,(demanddate::date))
        WHERE ecs41_origin IS NOT NULL AND NOT demandmaster_delete AND voc_status='V';
    CREATE UNIQUE INDEX ecs41_version_due ON public.mem_demand_master(brcode,(demanddate::date),ecs41_version)
        WHERE ecs41_origin IS NOT NULL;
    CREATE UNIQUE INDEX ecs41_active_office ON public.mem_demand_status(brcode,demand_id,office_id)
        WHERE ecs41_version IS NOT NULL AND is_active;
    CREATE UNIQUE INDEX ecs41_component ON public.mem_demand(brcode,demand_id,mem_id,demand_type,
        (CASE demand_type WHEN 'L' THEN loan_id WHEN 'D' THEN deposit_id
            WHEN 'R' THEN td_id WHEN 'S' THEN debtor_led_id END))
        WHERE ecs41_version IS NOT NULL AND is_active AND demand_type IN ('L','D','R','S');
    CREATE INDEX ecs41_master_lookup ON public.mem_demand_master(brcode,demanddate,isdemandupdated)
        WHERE NOT demandmaster_delete AND voc_status='V';
    CREATE INDEX ecs41_loan_dates ON public.loan_trn(brcode,loan_id,trn_date) WHERE NOT trntr_delete;
    CREATE INDEX ecs41_deposit_dates ON public.deposit_trn(brcode,mem_id,deposit_id,trn_date) WHERE is_active;
    CREATE INDEX ecs41_td_dates ON public.termdeposit_trn(brcode,td_id,trn_date) WHERE NOT td_delete;
    CREATE INDEX ecs41_member_dates ON public.mem_trn(brcode,mem_id,led_id,trn_date) WHERE NOT memtrn_delete;

    CREATE TABLE public.ecs41_sundry_link (
        brcode varchar(11) NOT NULL REFERENCES public.ecs41_cutover,
        due_date date NOT NULL, mem_id numeric NOT NULL, led_id numeric NOT NULL,
        demand_id numeric NOT NULL, detail_id numeric NOT NULL, mem_trn_id numeric NOT NULL,
        preliminary_id numeric NOT NULL, preliminary_detail_id numeric NOT NULL,
        amount ecs41_money NOT NULL CHECK(amount>0),
        PRIMARY KEY(brcode,due_date,mem_id,led_id),
        UNIQUE(brcode,mem_trn_id), UNIQUE(brcode,detail_id),
        CHECK(preliminary_id<>demand_id)
    );
    CREATE TABLE public.ecs41_office_snapshot (
        brcode varchar(11) NOT NULL REFERENCES public.ecs41_cutover,
        demand_id numeric NOT NULL, office_id numeric NOT NULL, version bigint NOT NULL CHECK(version>0),
        generated_at timestamp NOT NULL, usr_id numeric NOT NULL,
        template_version text NOT NULL, output_format text NOT NULL,
        display_data jsonb NOT NULL CHECK(jsonb_typeof(display_data)='object'
            AND display_data ?& ARRAY['branch','office','calculation_date','due_date','members','components','exclusions']),
        total ecs41_money NOT NULL CHECK(total>=0), excluded ecs41_money NOT NULL CHECK(excluded>=0),
        rendered_copy bytea NOT NULL CHECK(octet_length(rendered_copy)>0),
        PRIMARY KEY(brcode,demand_id,office_id,version)
    );
    CREATE TABLE public.ecs41_dispatch (
        brcode varchar(11) NOT NULL, demand_id numeric NOT NULL, office_id numeric NOT NULL,
        version bigint NOT NULL, dispatched_at timestamp NOT NULL, usr_id numeric NOT NULL,
        evidence text NOT NULL CHECK(btrim(evidence)<>''),
        PRIMARY KEY(brcode,demand_id,office_id,version,dispatched_at),
        FOREIGN KEY(brcode,demand_id,office_id,version) REFERENCES public.ecs41_office_snapshot
    );
    CREATE TABLE public.ecs41_projection (
        brcode varchar(11) NOT NULL, demand_id numeric NOT NULL, detail_id numeric NOT NULL,
        stream_id bigint NOT NULL, period_start date NOT NULL, due_date date NOT NULL,
        estimate ecs41_money NOT NULL CHECK(estimate>=0), assumptions jsonb NOT NULL,
        PRIMARY KEY(brcode,detail_id,stream_id),
        FOREIGN KEY(brcode,stream_id) REFERENCES public.ecs_interest_coverage,
        CHECK(period_start<due_date AND jsonb_typeof(assumptions)='object')
    );
    -- Projection reconciliation is a separate audit fact, never an earning.
    CREATE TABLE public.ecs41_projection_result (
        brcode varchar(11) NOT NULL, detail_id numeric NOT NULL, stream_id bigint NOT NULL,
        revision bigint NOT NULL CHECK(revision>0), actual ecs41_money NOT NULL CHECK(actual>=0),
        as_of date NOT NULL, usr_id numeric NOT NULL, evidence jsonb NOT NULL,
        PRIMARY KEY(brcode,detail_id,stream_id,revision),
        FOREIGN KEY(brcode,detail_id,stream_id) REFERENCES public.ecs41_projection
    );
    CREATE TABLE public.ecs_interest_allocation (
        brcode varchar(11) NOT NULL, stream_id bigint NOT NULL, event_id bigint NOT NULL,
        allocation_id bigint GENERATED ALWAYS AS IDENTITY,
        kind text NOT NULL CHECK(kind IN ('release','demand','settlement','reversal')),
        period_start date NOT NULL, period_end date NOT NULL, effective_date date NOT NULL,
        due_date date NOT NULL, destination_type text NOT NULL, destination_id numeric NOT NULL,
        demand_id numeric, detail_id numeric, amount ecs41_money NOT NULL CHECK(amount>0),
        reverses bigint, reason text, usr_id numeric NOT NULL, approved_by numeric,
        PRIMARY KEY(brcode,allocation_id),
        UNIQUE(brcode,event_id,allocation_id),
        UNIQUE(brcode,event_id,kind,destination_type,destination_id),
        FOREIGN KEY(brcode,stream_id,event_id) REFERENCES public.ecs_interest_event(brcode,stream_id,event_id),
        FOREIGN KEY(brcode,event_id,reverses) REFERENCES public.ecs_interest_allocation(brcode,event_id,allocation_id),
        CHECK(period_start<period_end AND (kind<>'release' OR effective_date>=due_date)),
        CHECK(kind<>'demand' OR (demand_id IS NOT NULL AND detail_id IS NOT NULL)),
        CHECK((kind='reversal' AND reverses IS NOT NULL AND reverses<>allocation_id
            AND approved_by IS NOT NULL AND approved_by<>usr_id AND nullif(btrim(reason),'') IS NOT NULL)
            OR (kind<>'reversal' AND reverses IS NULL))
    );
    CREATE UNIQUE INDEX ecs41_one_reversal ON public.ecs_interest_allocation(brcode,reverses)
        WHERE reverses IS NOT NULL;
    CREATE INDEX ecs41_alloc_due ON public.ecs_interest_allocation(brcode,stream_id,due_date,kind);
    CREATE INDEX ecs41_alloc_demand ON public.ecs_interest_allocation(brcode,demand_id,detail_id);
    CREATE TABLE public.ecs_day_end_summary (
        brcode varchar(11) NOT NULL REFERENCES public.ecs41_cutover,
        businessdate date NOT NULL, yr_id numeric NOT NULL, usr_id numeric NOT NULL,
        cutoff date NOT NULL, completed_at timestamp NOT NULL, rule_version text NOT NULL,
        outcome text NOT NULL CHECK(outcome IN ('ordinary','final','zero')),
        account_count bigint NOT NULL CHECK(account_count>=0), head_counts jsonb NOT NULL,
        payable_ordinary ecs41_money NOT NULL, payable_penal ecs41_money NOT NULL,
        payable_correction ecs41_money NOT NULL, payable_total ecs41_money NOT NULL,
        receivable_ordinary ecs41_money NOT NULL, receivable_penal ecs41_money NOT NULL,
        receivable_correction ecs41_money NOT NULL, receivable_total ecs41_money NOT NULL,
        annual_yr_id numeric, year_reconciliation jsonb, replaced_id numeric, final_id numeric,
        due_date date, next_date date, member_count bigint NOT NULL CHECK(member_count>=0),
        office_count bigint NOT NULL CHECK(office_count>=0),
        gross ecs41_money NOT NULL CHECK(gross>=0), excluded ecs41_money NOT NULL CHECK(excluded>=0),
        projected ecs41_money NOT NULL CHECK(projected BETWEEN 0 AND gross),
        salary_total ecs41_money NOT NULL CHECK(salary_total>=0),
        response jsonb NOT NULL CHECK(jsonb_typeof(response)='object' AND response<>'{}'::jsonb),
        PRIMARY KEY(brcode,businessdate), UNIQUE(brcode,final_id), UNIQUE(brcode,due_date),
        UNIQUE(brcode,annual_yr_id),
        FOREIGN KEY(brcode,annual_yr_id) REFERENCES public.ecs_td_schedule(brcode,yr_id)
            DEFERRABLE INITIALLY DEFERRED,
        CHECK(isfinite(businessdate) AND cutoff>businessdate),
        CHECK(payable_total=payable_ordinary+payable_penal+payable_correction
          AND receivable_total=receivable_ordinary+receivable_penal+receivable_correction),
        CHECK(gross=excluded+salary_total AND (final_id IS NULL OR replaced_id IS DISTINCT FROM final_id)),
        CHECK((outcome='ordinary' AND cutoff=businessdate+1 AND due_date IS NULL
            AND next_date IS NULL AND replaced_id IS NULL)
          OR (outcome IN ('final','zero') AND due_date IS NOT NULL AND next_date IS NOT NULL
            AND cutoff=(date_trunc('month',businessdate::timestamp)+interval '1 month')::date
            AND due_date>=cutoff AND due_date<cutoff+interval '1 month' AND next_date>due_date)),
        CHECK((outcome='final' AND final_id IS NOT NULL)
          OR (outcome<>'final' AND final_id IS NULL AND member_count=0 AND office_count=0 AND gross=0)),
        CHECK(CASE WHEN outcome<>'ordinary' AND extract(month FROM businessdate)=3
            THEN annual_yr_id IS NOT NULL AND annual_yr_id=yr_id AND year_reconciliation IS NOT NULL
                 AND jsonb_typeof(year_reconciliation)='object'
            ELSE annual_yr_id IS NULL AND year_reconciliation IS NULL END)
    );
    CREATE TABLE public.ecs41_correction (
        brcode varchar(11) NOT NULL REFERENCES public.ecs41_cutover,
        correction_id bigint GENERATED ALWAYS AS IDENTITY,
        original_type text NOT NULL, original_id numeric NOT NULL, replacement_type text NOT NULL,
        replacement_id numeric NOT NULL, effective_date date NOT NULL, reason text NOT NULL CHECK(btrim(reason)<>''),
        requested_by numeric NOT NULL, approved_by numeric NOT NULL, approved_at timestamp NOT NULL,
        impacts jsonb NOT NULL, PRIMARY KEY(brcode,correction_id),
        CHECK(requested_by<>approved_by AND (original_type,original_id)<>(replacement_type,replacement_id))
    );

    -- Historical tolerance is absolute, in rupees, per value. 1e-9 is
    -- ten times the largest observed float residue (1e-10), 1/10,000,000
    -- of a paise. Never apply it to new entries, projections, settlement,
    -- unposted lists, unsettled demands, ledger amounts or aggregate totals.
    -- Pin the eligible legacy population at installation. Later edits do not
    -- inherit a warning merely because the writer omitted a version marker.
    CREATE TABLE public.ecs41_legacy_residue (
        brcode varchar(11) NOT NULL, demand_id numeric NOT NULL, detail_id numeric NOT NULL,
        field_name text NOT NULL CHECK(field_name IN ('debtor_total','total_demand')),
        original_value numeric NOT NULL,
        PRIMARY KEY(brcode,detail_id,field_name),
        CHECK(original_value>=0 AND original_value<10000000000000000
          AND abs(original_value-round(original_value,2)) BETWEEN 0 AND 0.000000001
          AND original_value<>round(original_value,2))
    );
    -- Direct diagnostic queries should use extra_float_digits > 0. Both
    -- activation and close set it explicitly. A lower setting uses the pinned helper.
    CREATE VIEW public.ecs41_precision_review AS
    WITH raw AS (
        SELECT d.brcode,d.demand_id,d.id AS detail_id,d.demand_type,
               m.demanddate,m.isdemandupdated IS TRUE AND m.isrecoveryupdated IS TRUE
               AND m.ecs41_origin IS NULL AND d.ecs41_version IS NULL AS settled_legacy,
               f.field_name,
               CASE WHEN current_setting('extra_float_digits')::integer>0
                    THEN f.value::text::numeric ELSE public.ecs41_decimal(f.value) END AS original_value
          FROM mem_demand d JOIN mem_demand_master m USING(brcode,demand_id)
          CROSS JOIN LATERAL (VALUES ('total_demand',d.total_demand),
                                    ('debtor_total',d.debtor_total)) f(field_name,value)
         WHERE d.is_active AND d.demand_type IN ('L','D','R','S')
           AND (f.field_name='total_demand' OR d.demand_type='S')
           AND NOT m.demandmaster_delete AND m.voc_status='V'
           AND EXISTS(SELECT FROM gen_bank_name b WHERE b.brcode=d.brcode AND b.bank_type=3)
    ), issues AS (
        SELECT r.*, CASE WHEN original_value IS NULL THEN 'missing'
            WHEN original_value::text IN ('NaN','Infinity','-Infinity') THEN 'nonfinite'
            WHEN original_value<0 THEN 'negative'
            WHEN original_value>=10000000000000000 THEN 'out of range'
            WHEN original_value<>round(original_value,2) THEN 'fractional paise' END AS issue
        FROM raw r
    )
    SELECT i.*,round(i.original_value,2) AS rounded_rupees,
           abs(i.original_value-round(i.original_value,2)) AS difference_rupees,
           CASE WHEN i.issue='fractional paise' AND i.settled_legacy AND h.detail_id IS NOT NULL
                THEN 'warning' ELSE 'blocker' END AS severity
      FROM issues i LEFT JOIN ecs41_legacy_residue h
        ON (h.brcode,h.demand_id,h.detail_id,h.field_name,h.original_value)
          =(i.brcode,i.demand_id,i.detail_id,i.field_name,i.original_value)
     WHERE i.issue IS NOT NULL;

    INSERT INTO public.ecs41_legacy_residue(brcode,demand_id,detail_id,field_name,original_value)
        SELECT brcode,demand_id,detail_id,field_name,original_value
        FROM public.ecs41_precision_review WHERE issue='fractional paise'
          AND settled_legacy AND difference_rupees<=0.000000001;
    REVOKE ALL ON public.ecs41_legacy_residue FROM PUBLIC;
    -- Abort if any frozen field was lost or classified differently.
    IF (SELECT count(*) FROM public.ecs41_legacy_residue) <>
       (SELECT count(*) FROM public.ecs41_precision_review WHERE severity='warning')
    THEN RAISE EXCEPTION '41a historical precision inventory does not reconcile'; END IF;

    -- Inventory issues are visible without enabling any branch. Never auto-fix history.
    CREATE VIEW public.ecs41_review AS
    WITH ecs AS (SELECT brcode FROM gen_bank_name WHERE bank_type=3),
    live AS (SELECT m.* FROM mem_demand_master m JOIN ecs USING(brcode)
             WHERE NOT demandmaster_delete AND voc_status='V'),
    lines AS (SELECT d.* FROM mem_demand d JOIN ecs USING(brcode) WHERE is_active),
    offices AS (SELECT s.* FROM mem_demand_status s JOIN ecs USING(brcode) WHERE is_active)
    SELECT brcode,'duplicate live due date'::text AS issue,demanddate::date::text AS reference
        FROM live GROUP BY brcode,demanddate::date HAVING count(*)>1
    UNION ALL SELECT brcode,'missing schedule',demand_id::text FROM live WHERE demanddate IS NULL
    UNION ALL SELECT brcode,'duplicate active office',concat(demand_id,'/',office_id)
        FROM offices GROUP BY brcode,demand_id,office_id HAVING count(*)>1
    UNION ALL SELECT brcode,'duplicate component',concat(demand_id,'/',mem_id,'/',demand_type)
        FROM lines WHERE demand_type IN ('L','D','R','S')
        GROUP BY brcode,demand_id,mem_id,demand_type,
            CASE demand_type WHEN 'L' THEN loan_id WHEN 'D' THEN deposit_id
                 WHEN 'R' THEN td_id WHEN 'S' THEN debtor_led_id END HAVING count(*)>1
    UNION ALL SELECT brcode,field_name||': '||issue,detail_id::text
        FROM ecs41_precision_review WHERE severity='blocker'
    UNION ALL SELECT d.brcode,'orphan active line',d.id::text FROM lines d
        WHERE NOT EXISTS(SELECT FROM live m WHERE m.brcode=d.brcode AND m.demand_id=d.demand_id)
    UNION ALL SELECT s.brcode,'orphan active office',s.id::text FROM offices s
        WHERE NOT EXISTS(SELECT FROM live m WHERE m.brcode=s.brcode AND m.demand_id=s.demand_id)
    UNION ALL SELECT m.brcode,'inconsistent recovery flags',m.demand_id::text FROM live m
        WHERE EXISTS(SELECT FROM offices s WHERE s.brcode=m.brcode AND s.demand_id=m.demand_id
          AND ((NOT m.isdemandupdated AND (s.is_appropriated OR s.is_recovery_saved))
               OR (m.isrecoveryupdated AND NOT s.is_recovery_saved)))
    UNION ALL SELECT brcode,'unreviewed deposit',td_id::text FROM ecs_td_rule JOIN ecs USING(brcode)
        WHERE method='review'
    UNION ALL SELECT brcode,'unreconciled opening',stream_id::text FROM ecs_interest_coverage
        WHERE reconciled_by IS NULL
    UNION ALL SELECT m.brcode,'legacy posting for cutover target',m.demand_id::text
        FROM live m JOIN ecs41_cutover b USING(brcode)
        WHERE m.ecs41_origin IS NULL AND m.isdemandupdated
          AND date_trunc('month',m.demanddate::timestamp)=date_trunc('month',b.cutover_date::timestamp)+interval '1 month';

    CREATE FUNCTION public.ecs41_enrol() RETURNS trigger LANGUAGE plpgsql
    SET search_path=pg_catalog,public,pg_temp SET extra_float_digits=3 AS $fn$
    BEGIN
        PERFORM pg_advisory_xact_lock(hashtextextended('DP:'||NEW.brcode,0));
        IF NOT EXISTS(SELECT FROM gen_bank_name WHERE brcode=NEW.brcode AND bank_type=3) THEN
            RAISE EXCEPTION 'Invalid ECS branch %',NEW.brcode;
        END IF;
        IF TG_OP='UPDATE' AND (OLD.enabled OR OLD.brcode<>NEW.brcode) THEN
            RAISE EXCEPTION 'Active cutover or branch key cannot be rewritten';
        END IF;
        IF NEW.enabled THEN
            -- Require a review reference for historical warnings, never a blanket
            -- override for blockers. Keep the original values in the audit table.
            IF EXISTS(SELECT FROM ecs41_legacy_residue WHERE brcode=NEW.brcode)
              AND (jsonb_typeof(NEW.evidence->'legacy_precision_review') IS DISTINCT FROM 'string'
                OR nullif(btrim(NEW.evidence->>'legacy_precision_review'),'') IS NULL)
            THEN RAISE EXCEPTION 'Missing legacy precision reconciliation reference for %',NEW.brcode; END IF;
            IF TG_OP='INSERT' OR EXISTS(SELECT FROM ecs41_review WHERE brcode=NEW.brcode)
              OR NEW.expected_heads IS DISTINCT FROM (SELECT count(*) FROM ecs_interest_coverage WHERE brcode=NEW.brcode)
              OR EXISTS(SELECT FROM jsonb_each_text(NEW.evidence) e WHERE nullif(btrim(e.value),'') IS NULL
                        OR e.value IN ('false','{}','[]'))
              OR EXISTS(SELECT FROM ecs_interest_coverage c WHERE c.brcode=NEW.brcode AND
                 (c.opening_unpaid<>(SELECT coalesce(sum(amount),0) FROM ecs_interest_event e
                  WHERE e.brcode=c.brcode AND e.stream_id=c.stream_id AND e.kind='opening')))
            THEN RAISE EXCEPTION 'Resolve 41a inventory, opening balances and evidence for %',NEW.brcode; END IF;
        END IF;
        RETURN NEW;
    END $fn$;
    CREATE TRIGGER ecs41_enrol BEFORE INSERT OR UPDATE ON public.ecs41_cutover
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_enrol();

    -- One branch/account/head per posting. Only new day-end rows require zero
    -- cash fields. Existing receipt and settlement rows retain their real vouchers.
    CREATE VIEW public.ecs41_ledger AS
    SELECT brcode,'loan_trn'::text ledger_type,trn_id ledger_id,loan_id account_id,
        NULL::numeric member_id,trn_date::date posted,yr_id,voc_id,
        intcalc_amt::text::numeric ordinary,picalc_amt::text::numeric penal,
        disb_amt=0 AND prlcoll_amt=0 AND intcoll_amt=0 AND picoll_amt=0 AND iodcoll_amt=0 cash_free
        FROM loan_trn WHERE NOT trntr_delete AND voc_status='V'
    UNION ALL SELECT brcode,'deposit_trn',trn_id,deposit_id,mem_id,trn_date::date,yr_id,voc_id,
        interest_calculated_amount::text::numeric,penal_interest_calculated_amount::text::numeric,
        receipt_amount=0 AND paid_amount=0 AND interest_paid_amount=0 AND penal_interest_received_amount=0
        FROM deposit_trn WHERE is_active
    UNION ALL SELECT brcode,'termdeposit_trn',tdtrn_id,td_id,NULL::numeric,trn_date::date,yr_id,voc_id,
        interestcalculatedamount::text::numeric,penalcalculatedamount::text::numeric,
        depositreceiptamount=0 AND depositpaidamount=0 AND interestpaidamount=0 AND penalreceivedamount=0
        FROM termdeposit_trn WHERE NOT td_delete AND voc_status='V'
    UNION ALL SELECT brcode,'mem_trn',mem_trn_id,led_id,mem_id,trn_date::date,yr_id,voc_id,
        intcalc_amt::text::numeric,NULL::numeric,pmt_amt=0 AND rpt_amt=0 AND intpaid_amt=0
        FROM mem_trn WHERE NOT memtrn_delete AND voc_status='V';

    -- One transaction per branch. The future application must take the same DP:
    -- lock BEFORE its first business read. Triggers cannot serialize legacy clients.
    CREATE FUNCTION public.ecs41_event_guard() RETURNS trigger LANGUAGE plpgsql
    SET search_path=pg_catalog,public,pg_temp SET extra_float_digits=3 AS $fn$
    DECLARE c ecs_interest_coverage%ROWTYPE; live boolean; prior numeric;
    BEGIN
        SELECT enabled INTO STRICT live FROM ecs41_cutover WHERE brcode=NEW.brcode;
        IF live=(NEW.kind='opening') THEN RAISE EXCEPTION 'Wrong event phase for %',NEW.kind; END IF;
        SELECT * INTO STRICT c FROM ecs_interest_coverage WHERE brcode=NEW.brcode
            AND stream_id=NEW.stream_id FOR UPDATE;
        IF c.head<>NEW.head OR (NEW.kind='opening' AND NEW.period_end>c.opening_date) THEN
            RAISE EXCEPTION 'Head or opening boundary mismatch for stream %',NEW.stream_id;
        END IF;
        IF NEW.kind<>'opening' AND EXISTS(SELECT FROM ecs_day_end_summary s
            WHERE s.brcode=NEW.brcode AND s.businessdate=NEW.businessdate) THEN
            RAISE EXCEPTION 'Interest business day already closed';
        END IF;
        IF NEW.ledger_id IS NOT NULL AND (SELECT count(*) FROM ecs41_ledger l
            WHERE l.brcode=NEW.brcode AND l.ledger_type=NEW.ledger_type AND l.ledger_id=NEW.ledger_id
             AND l.account_id=c.account_id AND (l.member_id IS NULL OR l.member_id=c.member_id)
             AND l.ledger_type=CASE c.product WHEN 'LOAN' THEN 'loan_trn' WHEN 'D' THEN 'deposit_trn'
                   WHEN 'OTHER' THEN 'mem_trn' ELSE 'termdeposit_trn' END
             AND l.yr_id=NEW.yr_id AND l.posted=NEW.businessdate
             AND NEW.amount=CASE NEW.head WHEN 'ordinary' THEN l.ordinary ELSE l.penal END
             AND (NEW.source<>'day_end' OR (l.cash_free AND l.voc_id=NEW.brcode::numeric*10000000)))<>1
        THEN RAISE EXCEPTION 'Missing or inconsistent interest ledger %/%',NEW.ledger_type,NEW.ledger_id; END IF;
        IF NEW.kind IN ('earning','checkpoint') THEN
            IF NEW.period_start<>c.first_uncovered THEN RAISE EXCEPTION 'Gap or repeat on stream %',NEW.stream_id; END IF;
            UPDATE ecs_interest_coverage SET first_uncovered=NEW.period_end,anchor_date=NEW.anchor_date,
                exact_accumulated=NEW.exact_target,posted_target=NEW.posted_target,version=version+1,
                inputs=NEW.inputs,rule_version=NEW.rule_version
                WHERE brcode=NEW.brcode AND stream_id=NEW.stream_id;
        ELSIF NEW.kind='correction' THEN
            SELECT amount INTO STRICT prior FROM ecs_interest_event WHERE brcode=NEW.brcode
              AND stream_id=NEW.stream_id AND event_id=NEW.corrects AND kind IN ('earning','opening');
            SELECT prior+coalesce(sum(amount),0) INTO prior FROM ecs_interest_event
                WHERE brcode=NEW.brcode AND corrects=NEW.corrects;
            IF prior<0 OR EXISTS(
                SELECT FROM ecs_interest_allocation a
                WHERE a.brcode=NEW.brcode AND a.event_id=NEW.corrects AND a.kind<>'reversal'
                AND NOT EXISTS(SELECT FROM ecs_interest_allocation r WHERE r.brcode=a.brcode AND r.reverses=a.allocation_id)
                GROUP BY a.kind HAVING sum(a.amount)>prior
            ) THEN
                RAISE EXCEPTION 'Correction exceeds unallocated entitlement. Reconcile affected allocations first';
            END IF;
            UPDATE ecs_interest_coverage SET version=version+1,posted_target=NEW.posted_target,
                exact_accumulated=NEW.exact_target,inputs=NEW.inputs
                WHERE brcode=NEW.brcode AND stream_id=NEW.stream_id;
        END IF;
        RETURN NEW;
    END $fn$;
    CREATE TRIGGER ecs41_event_guard AFTER INSERT ON public.ecs_interest_event
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_event_guard();

    -- Allocate against the original earning plus signed corrections. Release,
    -- demand and settlement describe different uses of the same entitlement.
    -- One canonical release destination per event and contractual due date.
    CREATE UNIQUE INDEX ecs41_release_once ON public.ecs_interest_allocation(brcode,event_id,due_date)
        WHERE kind='release';
    CREATE FUNCTION public.ecs41_allocate() RETURNS trigger LANGUAGE plpgsql
    SET search_path=pg_catalog,public,pg_temp AS $fn$
    DECLARE capacity numeric; allocated numeric; base ecs_interest_event%ROWTYPE;
    BEGIN
        UPDATE ecs_interest_coverage SET version=version+1
            WHERE brcode=NEW.brcode AND stream_id=NEW.stream_id;
        SELECT * INTO STRICT base FROM ecs_interest_event WHERE brcode=NEW.brcode
           AND stream_id=NEW.stream_id AND event_id=NEW.event_id AND kind IN ('opening','earning');
        IF NEW.kind='reversal' THEN
            IF NOT EXISTS(SELECT FROM ecs_interest_allocation a WHERE a.brcode=NEW.brcode
                AND a.event_id=NEW.event_id AND a.allocation_id=NEW.reverses AND a.kind<>'reversal'
                AND a.amount=NEW.amount AND a.due_date=NEW.due_date) THEN
                RAISE EXCEPTION 'A reversal must match the original allocation';
            END IF;
            RETURN NEW;
        END IF;
        IF NEW.kind='release' AND base.due_date IS NOT NULL AND NEW.due_date<>base.due_date THEN
            RAISE EXCEPTION 'Release date differs from scheduled due date';
        END IF;
        IF NEW.kind='demand' AND NOT EXISTS(SELECT FROM mem_demand d JOIN mem_demand_master m
          USING(brcode,demand_id) WHERE d.brcode=NEW.brcode AND d.demand_id=NEW.demand_id
          AND d.id=NEW.detail_id AND d.is_active AND NOT m.demandmaster_delete AND m.voc_status='V'
          AND m.ecs41_origin='final') THEN RAISE EXCEPTION 'Invalid final line'; END IF;
        SELECT base.amount+coalesce(sum(amount),0) INTO capacity FROM ecs_interest_event
            WHERE brcode=NEW.brcode AND corrects=NEW.event_id;
        SELECT coalesce(sum(a.amount),0) INTO allocated FROM ecs_interest_allocation a
            WHERE a.brcode=NEW.brcode AND a.event_id=NEW.event_id AND a.kind=NEW.kind
            AND NOT EXISTS(SELECT FROM ecs_interest_allocation r WHERE r.brcode=a.brcode AND r.reverses=a.allocation_id);
        IF allocated+NEW.amount>capacity THEN RAISE EXCEPTION 'Over-allocation on event %',NEW.event_id; END IF;
        RETURN NEW;
    END $fn$;
    CREATE TRIGGER ecs41_allocate BEFORE INSERT ON public.ecs_interest_allocation
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_allocate();

    CREATE FUNCTION public.ecs41_sundry_guard() RETURNS trigger LANGUAGE plpgsql
    SET search_path=pg_catalog,public,pg_temp SET extra_float_digits=3 AS $fn$
    BEGIN
        IF (SELECT count(*) FROM mem_trn t JOIN mem_demand d ON d.brcode=t.brcode
              AND d.id=NEW.detail_id AND d.demand_id=NEW.demand_id
            JOIN mem_demand_master m ON m.brcode=d.brcode AND m.demand_id=d.demand_id
            JOIN mem_demand p ON p.brcode=m.brcode AND p.demand_id=NEW.preliminary_id
              AND p.id=NEW.preliminary_detail_id
            JOIN mem_demand_master oldm ON oldm.brcode=p.brcode AND oldm.demand_id=p.demand_id
            WHERE t.brcode=NEW.brcode AND t.mem_trn_id=NEW.mem_trn_id AND t.mem_id=NEW.mem_id
              AND t.led_id=NEW.led_id AND t.trn_type=1 AND t.trn_date::date=NEW.due_date
              AND t.demand_amt=NEW.amount AND t.pmt_amt=0 AND t.rpt_amt=0
              AND t.voc_id=NEW.brcode::numeric*10000000 AND NOT t.memtrn_delete AND t.voc_status='V'
              AND d.mem_id=t.mem_id AND d.debtor_led_id=t.led_id AND d.demand_type='S' AND d.is_active
              AND d.ecs41_debtor_total=NEW.amount AND m.demanddate::date=NEW.due_date
              AND m.ecs41_origin='final' AND m.ecs41_replaces=p.demand_id
              AND oldm.demandmaster_delete AND NOT oldm.isdemandupdated AND NOT p.is_active
              AND oldm.demanddate::date=NEW.due_date AND p.demand_type='S' AND p.mem_id=d.mem_id
              AND p.debtor_led_id=t.led_id AND p.debtor_total::text::numeric=NEW.amount)<>1
        THEN RAISE EXCEPTION 'Unmatched or changed sundry demand %/%',NEW.brcode,NEW.detail_id; END IF;
        RETURN NEW;
    END $fn$;
    CREATE TRIGGER ecs41_sundry_guard BEFORE INSERT ON public.ecs41_sundry_link
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_sundry_guard();

    CREATE FUNCTION public.ecs41_close_guard() RETURNS trigger LANGUAGE plpgsql
    SET search_path=pg_catalog,public,pg_temp SET extra_float_digits=3 AS $fn$
    DECLARE totals record;
    BEGIN
        IF NOT EXISTS(SELECT FROM ecs41_cutover WHERE brcode=NEW.brcode AND enabled
            AND cutover_date<=NEW.businessdate) OR EXISTS(SELECT FROM ecs41_review WHERE brcode=NEW.brcode)
        THEN RAISE EXCEPTION 'Branch is not ready for 41a close'; END IF;
        IF NEW.outcome<>'ordinary' AND EXISTS(
            SELECT FROM mem_demand_master m WHERE m.brcode=NEW.brcode AND NOT m.demandmaster_delete
              AND m.voc_status='V' AND m.demanddate::date<NEW.due_date
              AND (m.isdemandupdated IS NOT TRUE OR m.isrecoveryupdated IS NOT TRUE
                OR EXISTS(SELECT FROM mem_demand_status s WHERE s.brcode=m.brcode
                   AND s.demand_id=m.demand_id AND s.is_active AND s.is_recovery_saved IS NOT TRUE))
        ) THEN RAISE EXCEPTION 'Unresolved prior demand or office recovery'; END IF;
        IF NEW.outcome<>'ordinary' AND NOT EXISTS(SELECT FROM business_day b
           WHERE b.brcode=NEW.brcode AND b.calendar_date::date=NEW.due_date AND NOT b.calendar_delete
           AND b.yr_id IS NOT NULL AND (NEW.annual_yr_id IS NULL OR b.yr_id<>NEW.yr_id))
        THEN RAISE EXCEPTION 'Missing due-date year or calendar'; END IF;
        IF NEW.outcome='final' AND NOT EXISTS(SELECT FROM mem_demand_master m
            WHERE m.brcode=NEW.brcode AND m.demand_id=NEW.final_id AND m.isdemandupdated
              AND m.ecs41_origin='final' AND NOT m.demandmaster_delete AND m.voc_status='V'
              AND m.demanddate::date=NEW.due_date AND m.nextdemanddate::date=NEW.next_date
              AND m.yr_id=NEW.yr_id AND m.demandcalculationdate::date=NEW.businessdate
              AND m.ecs41_replaces IS NOT DISTINCT FROM NEW.replaced_id)
        THEN RAISE EXCEPTION 'Final demand does not match closing summary'; END IF;
        IF NEW.outcome='zero' AND EXISTS(SELECT FROM mem_demand_master m WHERE m.brcode=NEW.brcode
           AND m.demanddate::date=NEW.due_date AND NOT m.demandmaster_delete AND m.voc_status='V')
        THEN RAISE EXCEPTION 'Verified zero conflicts with active demand'; END IF;
        IF NEW.annual_yr_id IS NOT NULL AND NOT EXISTS(SELECT FROM ecs_td_schedule s WHERE
            s.brcode=NEW.brcode AND s.yr_id=NEW.annual_yr_id AND s.businessdate=NEW.businessdate
            AND s.ecs41_schema_version IS NOT NULL)
        THEN RAISE EXCEPTION 'Missing versioned March schedule'; END IF;
        IF EXISTS(SELECT FROM mem_demand d WHERE d.brcode=NEW.brcode AND d.demand_id=NEW.final_id
            AND d.is_active AND d.demand_type='S' AND NOT EXISTS(SELECT FROM ecs41_sundry_link l
            WHERE l.brcode=d.brcode AND l.detail_id=d.id AND l.demand_id=d.demand_id))
        THEN RAISE EXCEPTION 'Unlinked sundry line'; END IF;
        IF EXISTS (
            SELECT day_no FROM generate_series(0,
              (date_trunc('month',NEW.businessdate::timestamp)+interval '1 month')::date-NEW.businessdate-1) day_no
            LEFT JOIN business_day b ON b.brcode=NEW.brcode AND b.calendar_date::date=NEW.businessdate+day_no
              AND b.yr_id=NEW.yr_id AND NOT b.calendar_delete
            GROUP BY day_no HAVING count(b.calendar_date)<>1
              OR (day_no=0 AND bool_or(b.calendar_status='H'))
        ) OR (NEW.outcome='ordinary') IS DISTINCT FROM EXISTS (
            SELECT FROM business_day b WHERE b.brcode=NEW.brcode AND NOT b.calendar_delete
              AND b.calendar_date::date>NEW.businessdate AND b.calendar_status IS DISTINCT FROM 'H'
              AND b.calendar_date<date_trunc('month',NEW.businessdate::timestamp)+interval '1 month'
        ) THEN RAISE EXCEPTION 'Incomplete calendar or incorrect close type'; END IF;
        IF NEW.outcome='final' THEN
            SELECT count(DISTINCT d.mem_id) members,coalesce(sum(d.total_demand::text::numeric),0) gross,
                coalesce(sum(d.total_demand::text::numeric) FILTER(WHERE d.stop_demand),0) excluded
              INTO totals FROM mem_demand d WHERE d.brcode=NEW.brcode AND d.demand_id=NEW.final_id
                AND d.is_active AND d.demand_type IN ('L','D','R','S');
            IF totals.members=0 OR totals.members<>NEW.member_count OR totals.gross<>NEW.gross
              OR totals.excluded<>NEW.excluded OR NEW.office_count=0
              OR NEW.office_count<>(SELECT count(*) FROM mem_demand_status WHERE brcode=NEW.brcode
                AND demand_id=NEW.final_id AND is_active AND NOT is_appropriated AND NOT is_recovery_saved)
              OR NEW.projected<>(SELECT coalesce(sum(estimate),0) FROM ecs41_projection
                WHERE brcode=NEW.brcode AND demand_id=NEW.final_id)
            THEN RAISE EXCEPTION 'Demand totals, projection or office counts disagree'; END IF;
        END IF;
        SELECT coalesce(sum(e.amount) FILTER(WHERE c.direction='payable' AND e.kind='earning' AND e.head='ordinary'),0) po,
               coalesce(sum(e.amount) FILTER(WHERE c.direction='payable' AND e.kind='earning' AND e.head='penal'),0) pp,
               coalesce(sum(e.amount) FILTER(WHERE c.direction='payable' AND e.kind='correction'),0) pc,
               coalesce(sum(e.amount) FILTER(WHERE c.direction='receivable' AND e.kind='earning' AND e.head='ordinary'),0) ro,
               coalesce(sum(e.amount) FILTER(WHERE c.direction='receivable' AND e.kind='earning' AND e.head='penal'),0) rp,
               coalesce(sum(e.amount) FILTER(WHERE c.direction='receivable' AND e.kind='correction'),0) rc
          INTO totals FROM ecs_interest_event e JOIN ecs_interest_coverage c USING(brcode,stream_id)
          WHERE e.brcode=NEW.brcode AND e.businessdate=NEW.businessdate AND e.source='day_end';
        IF (totals.po,totals.pp,totals.pc,totals.ro,totals.rp,totals.rc)
            IS DISTINCT FROM (NEW.payable_ordinary,NEW.payable_penal,NEW.payable_correction,
                              NEW.receivable_ordinary,NEW.receivable_penal,NEW.receivable_correction) THEN
            RAISE EXCEPTION 'Daily payable/receivable totals do not reconcile';
        END IF;
        RETURN NEW;
    END $fn$;
    CREATE TRIGGER ecs41_close_guard BEFORE INSERT ON public.ecs_day_end_summary
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_close_guard();

    -- Registered writers supply origin/version explicitly. Reject unmarked
    -- new masters and collisions with still-live pre-cutover calculations.
    CREATE FUNCTION public.ecs41_demand_guard() RETURNS trigger LANGUAGE plpgsql
    SET search_path=pg_catalog,public,pg_temp AS $fn$
    DECLARE active_branch boolean; parent_version bigint;
    BEGIN
        IF TG_OP='DELETE' THEN
            IF OLD.ecs41_origin IS NOT NULL THEN RAISE EXCEPTION 'Retain 41a master history'; END IF;
            RETURN OLD;
        END IF;
        SELECT enabled INTO active_branch FROM ecs41_cutover WHERE brcode=NEW.brcode;
        IF TG_TABLE_NAME='mem_demand_master' THEN
            IF TG_OP='UPDATE' AND OLD.ecs41_origin IS NOT NULL THEN
                IF (NEW.brcode,NEW.demand_id,NEW.demanddate,NEW.ecs41_origin,NEW.ecs41_version)
                   IS DISTINCT FROM (OLD.brcode,OLD.demand_id,OLD.demanddate,OLD.ecs41_origin,OLD.ecs41_version)
                   OR (OLD.isdemandupdated AND (NEW.isdemandupdated IS NOT TRUE OR NEW.demandmaster_delete IS NOT FALSE
                       OR NEW.voc_status IS DISTINCT FROM 'V')) THEN
                    RAISE EXCEPTION 'Cannot reverse or rekey a final demand';
                END IF;
            END IF;
            IF NEW.ecs41_origin IS NULL THEN
                IF active_branch IS NOT TRUE THEN RETURN NEW; END IF;
                IF TG_OP='UPDATE' THEN
                    IF (NEW.brcode,NEW.demand_id,NEW.demanddate,NEW.isdemandupdated)
                        IS DISTINCT FROM (OLD.brcode,OLD.demand_id,OLD.demanddate,OLD.isdemandupdated)
                        OR (OLD.demandmaster_delete AND NOT NEW.demandmaster_delete)
                        OR (OLD.voc_status IS DISTINCT FROM 'V' AND NEW.voc_status='V')
                    THEN RAISE EXCEPTION 'Legacy demand requires reconciliation'; END IF;
                    RETURN NEW;
                END IF;
            END IF;
            IF active_branch IS NOT TRUE OR NEW.ecs41_origin IS NULL THEN RAISE EXCEPTION 'Invalid 41a master phase'; END IF;
            PERFORM pg_advisory_xact_lock(hashtextextended('DP:'||NEW.brcode,0));
            IF NOT NEW.demandmaster_delete AND NEW.voc_status='V' AND EXISTS(SELECT FROM mem_demand_master m
                WHERE m.brcode=NEW.brcode AND m.demanddate::date=NEW.demanddate::date
                  AND m.demand_id<>NEW.demand_id AND NOT m.demandmaster_delete AND m.voc_status='V')
            THEN RAISE EXCEPTION 'Another live demand exists for %',NEW.demanddate; END IF;
        ELSE
            IF active_branch IS NOT TRUE THEN
                IF NEW.ecs41_version IS NOT NULL THEN RAISE EXCEPTION 'Branch not enabled'; END IF;
                RETURN NEW;
            END IF;
            SELECT ecs41_version INTO STRICT parent_version FROM mem_demand_master
                WHERE brcode=NEW.brcode AND demand_id=NEW.demand_id;
            IF parent_version IS DISTINCT FROM NEW.ecs41_version THEN RAISE EXCEPTION 'Demand version mismatch'; END IF;
        END IF;
        RETURN NEW;
    END $fn$;
    CREATE TRIGGER ecs41_master_guard BEFORE INSERT OR UPDATE OR DELETE ON public.mem_demand_master
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_demand_guard();
    CREATE TRIGGER ecs41_detail_guard BEFORE INSERT OR UPDATE ON public.mem_demand
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_demand_guard();
    CREATE TRIGGER ecs41_office_guard BEFORE INSERT OR UPDATE ON public.mem_demand_status
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_demand_guard();

    CREATE FUNCTION public.ecs41_reference_guard() RETURNS trigger LANGUAGE plpgsql
    SET search_path=pg_catalog,public,pg_temp AS $fn$
    BEGIN
        IF TG_TABLE_NAME='ecs41_office_snapshot' THEN
            IF NOT EXISTS(SELECT FROM mem_demand_master m JOIN mem_demand_status s USING(brcode,demand_id)
                WHERE m.brcode=NEW.brcode AND m.demand_id=NEW.demand_id AND s.office_id=NEW.office_id
                AND s.is_active AND NOT m.isdemandupdated AND NOT m.demandmaster_delete AND m.voc_status='V')
            THEN RAISE EXCEPTION 'Snapshot requires a live preliminary office'; END IF;
        ELSE
            IF NOT EXISTS(SELECT FROM mem_demand_master m JOIN mem_demand d USING(brcode,demand_id)
                JOIN ecs_interest_coverage c ON c.brcode=d.brcode AND c.member_id=d.mem_id
                  AND c.product='LOAN' AND c.account_id=d.loan_id
                WHERE m.brcode=NEW.brcode AND m.demand_id=NEW.demand_id AND d.id=NEW.detail_id
                AND d.demand_type='L' AND c.stream_id=NEW.stream_id AND d.is_active
                AND m.demanddate::date=NEW.due_date AND NOT m.demandmaster_delete AND m.voc_status='V')
            THEN RAISE EXCEPTION 'Projection does not match demand account and period'; END IF;
        END IF;
        RETURN NEW;
    END $fn$;
    CREATE TRIGGER ecs41_snapshot_guard BEFORE INSERT ON public.ecs41_office_snapshot
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_reference_guard();
    CREATE TRIGGER ecs41_projection_guard BEFORE INSERT ON public.ecs41_projection
        FOR EACH ROW EXECUTE FUNCTION public.ecs41_reference_guard();

    CREATE FUNCTION public.ecs41_immutable() RETURNS trigger LANGUAGE plpgsql AS $fn$
    BEGIN
        RAISE EXCEPTION '41a history is immutable on %',TG_TABLE_NAME;
    END $fn$;
    CREATE TRIGGER ecs41_residue_frozen BEFORE INSERT OR TRUNCATE ON public.ecs41_legacy_residue
        FOR EACH STATEMENT EXECUTE FUNCTION public.ecs41_immutable();
    CREATE TRIGGER ecs41_cutover_history BEFORE DELETE ON public.ecs41_cutover
        FOR EACH ROW WHEN (OLD.enabled) EXECUTE FUNCTION public.ecs41_immutable();
    CREATE TRIGGER ecs41_schedule_history BEFORE UPDATE OR DELETE ON public.ecs_td_schedule
        FOR EACH ROW WHEN (OLD.ecs41_schema_version IS NOT NULL) EXECUTE FUNCTION public.ecs41_immutable();
    CREATE TABLE public.ecs41_install (
        revision text PRIMARY KEY, installed_at timestamp NOT NULL,
        original_type text NOT NULL, member_rows bigint NOT NULL, catalog_snapshot jsonb NOT NULL
    );
    FOR history_table IN SELECT unnest(ARRAY['ecs_interest_event','ecs_interest_allocation',
        'ecs_day_end_summary','ecs41_office_snapshot','ecs41_dispatch','ecs41_sundry_link',
        'ecs41_projection','ecs41_projection_result','ecs41_correction','ecs41_legacy_residue','ecs41_install'])
    LOOP
        EXECUTE format('CREATE TRIGGER ecs41_history BEFORE UPDATE OR DELETE ON public.%I
            FOR EACH ROW EXECUTE FUNCTION public.ecs41_immutable()',history_table);
    END LOOP;
    ALTER TABLE public.mem_demand_master VALIDATE CONSTRAINT ecs41_master_fields;
    ALTER TABLE public.mem_demand VALIDATE CONSTRAINT ecs41_detail_fields;
    ALTER TABLE public.mem_demand VALIDATE CONSTRAINT ecs41_exact_total;
    ALTER TABLE public.mem_demand_status VALIDATE CONSTRAINT ecs41_status_fields;

    -- Store definitions rather than relying on IF NOT EXISTS to hide wrong objects.
    CREATE VIEW public.ecs41_catalog AS
    WITH objects AS (
        SELECT oid,relname,relkind FROM pg_class WHERE relnamespace='public'::regnamespace AND
          (relname ~ '^ecs41_' OR relname IN ('ecs_interest_event','ecs_interest_coverage',
             'ecs_interest_allocation','ecs_day_end_summary'))
    ), definitions AS (
        SELECT 'column' AS part,c.relname::text AS obj,a.attname::text AS item,
            concat(format_type(a.atttypid,a.atttypmod),':',a.attnotnull,':',a.attidentity,':',
                   pg_get_expr(d.adbin,d.adrelid)) AS definition
        FROM pg_attribute a JOIN pg_class c ON c.oid=a.attrelid
        LEFT JOIN pg_attrdef d ON d.adrelid=a.attrelid AND d.adnum=a.attnum
        WHERE a.attnum>0 AND NOT a.attisdropped AND c.relnamespace='public'::regnamespace
          AND (c.oid IN (SELECT oid FROM objects WHERE relkind IN ('r','v'))
               OR a.attname ~ '^ecs41_' OR (c.relname='mem_trn' AND a.attname='demand_amt'))
        UNION ALL SELECT 'constraint',conrelid::regclass::text,conname,pg_get_constraintdef(oid)||convalidated::text
          FROM pg_constraint WHERE connamespace='public'::regnamespace
          AND (conrelid IN (SELECT oid FROM objects) OR conname ~ '^ecs41_')
        UNION ALL SELECT 'index',indrelid::regclass::text,indexrelid::regclass::text,
            pg_get_indexdef(indexrelid)||indisvalid::text FROM pg_index
          WHERE indrelid IN (SELECT oid FROM objects) OR indexrelid IN (SELECT oid FROM objects)
        UNION ALL SELECT 'trigger',tgrelid::regclass::text,tgname,pg_get_triggerdef(oid)||tgenabled::text
          FROM pg_trigger WHERE tgname ~ '^ecs41_' AND tgrelid IN
            (SELECT oid FROM pg_class WHERE relnamespace='public'::regnamespace)
        UNION ALL SELECT 'function',proname,'',pg_get_functiondef(oid) FROM pg_proc
          WHERE pronamespace='public'::regnamespace AND proname ~ '^ecs41_' AND prokind='f'
        UNION ALL SELECT 'view',relname,'',pg_get_viewdef(oid) FROM objects WHERE relkind='v'
    )
    SELECT jsonb_agg(to_jsonb(x) ORDER BY part,obj,item,definition) AS snapshot FROM definitions x;
    INSERT INTO public.ecs41_install
        SELECT '41a.2',localtimestamp,source_type,(SELECT count(*) FROM pg_temp.ecs41_before),snapshot
        FROM public.ecs41_catalog;
END $install$;

DO $verify$
BEGIN
    IF (SELECT count(*) FROM public.ecs41_install)<>1 OR NOT EXISTS(
        SELECT FROM public.ecs41_install i CROSS JOIN public.ecs41_catalog c
         WHERE i.revision='41a.2' AND i.catalog_snapshot=c.snapshot)
    THEN RAISE EXCEPTION '41a catalog drift. Inspect definitions and invalid indexes before proceeding.'; END IF;
    IF NOT EXISTS(SELECT FROM pg_attribute WHERE attrelid='public.mem_trn'::regclass
       AND attname='demand_amt' AND format_type(atttypid,atttypmod)='numeric(18,2)')
    THEN RAISE EXCEPTION 'Missing exact mem_trn demand amount'; END IF;
END $verify$;
-- Review results. A successful schema installation is not permission to enable.
SELECT revision,installed_at,original_type,member_rows FROM public.ecs41_install;
SELECT brcode,issue,count(*) AS affected FROM public.ecs41_review GROUP BY brcode,issue ORDER BY 1,2;
-- One S line can have two affected fields. Count distinct lines separately.
SELECT brcode,severity,demand_type,count(DISTINCT detail_id) AS affected_lines,
       count(*) AS affected_fields,max(difference_rupees) AS max_difference_rupees
FROM public.ecs41_precision_review GROUP BY brcode,severity,demand_type ORDER BY 1,2,3;
SELECT b.brcode,coalesce(c.enabled,false) AS enabled,c.cutover_date,c.expected_heads,
    (SELECT count(*) FROM public.ecs_interest_coverage h WHERE h.brcode=b.brcode) AS inventoried_heads
FROM public.gen_bank_name b LEFT JOIN public.ecs41_cutover c USING(brcode)
WHERE b.bank_type=3 ORDER BY b.brcode;

-- All effects including the receipt are still inside the same transaction.
DO $finish$
BEGIN
    IF EXISTS (SELECT FROM public.ecs41_cutover)
       OR EXISTS (SELECT FROM public.ecs_interest_coverage)
       OR EXISTS (SELECT FROM public.ecs_interest_event)
       OR EXISTS (SELECT FROM public.ecs_interest_allocation)
       OR EXISTS (SELECT FROM public.ecs_day_end_summary)
       OR EXISTS (SELECT FROM public.ecs_recovery_receipt_ledgers)
       OR EXISTS (SELECT FROM public.ecs_td_schedule)
       OR EXISTS (SELECT FROM public.ecs_td_rule)
       OR EXISTS (SELECT FROM public.ecs_td_viewer) THEN
        RAISE EXCEPTION 'Unexpected enrolment, interest activity or seeded business data';
    END IF;
    IF NOT EXISTS (SELECT FROM public.ecs41_install WHERE revision='41a.2'
          AND original_type='integer' AND member_rows=(SELECT count(*) FROM public.mem_trn)) THEN
        RAISE EXCEPTION 'Unexpected source or member ledger count';
    END IF;
END
$finish$;
SELECT count(*) AS member_rows,count(demand_amt) AS nonnull_amounts,
       min(demand_amt) AS smallest,max(demand_amt) AS largest,sum(demand_amt) AS total_after
FROM public.mem_trn;
\if :do_apply
  COMMIT;
  \echo 'Prerequisites committed. Verify release permissions and run deployment preview.'
\else
  ROLLBACK;
  \echo 'Rehearsal rolled back. No prerequisite schema retained.'
\endif
\endif

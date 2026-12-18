-- Locker setup for every ECS branch (gen_bank_name.bank_type = 3): see 03-ecs-locker-setup.md.
--
-- For each ECS branch this makes sure there are:
--   * three ledgers: LOCKER DEPOSIT, INTEREST PAID ON LOCKER DEPOSIT and LOCKER RENT RECEIVED. Each takes its group
--     and flags from the branch's STAFF SECURITY DEPOSIT, INTEREST PAID ON SECURITY DEPOSIT and MISC INCOME - OTHER
--     ITEMS ledgers, and gets a zero fin_ledger_trn row for every financial year of the branch, as the General
--     Ledger page does;
--   * a locker deposit scheme (termdeposit_schemes, type L) on the first two ledgers. Allotment (acc 55) opens the
--     deposit under it;
--   * a locker_settings row whose rent ledger exists in the branch.
--
-- Idempotent: what already exists is kept. A ledger is matched by branch and name, a scheme by branch and type L,
-- and settings by branch. A settings row is changed only when its rent ledger is missing from the branch.
-- Ids are the branch code followed by a running number (MAX + 1), as the app allocates them.
-- Run it on each ECS database, e.g. psql -d ecs_test -f specs/lockers/03-ecs-locker-setup.sql

BEGIN;

LOCK TABLE fin_ledger, fin_ledger_trn, termdeposit_schemes, locker_settings IN SHARE ROW EXCLUSIVE MODE;

-- Returns the branch ledger named p_name, creating it from the branch's p_template ledger when it is missing.
CREATE FUNCTION pg_temp.locker_ledger(p_br text, p_name text, p_template text) RETURNS numeric
LANGUAGE plpgsql AS $$
DECLARE
    t       fin_ledger%ROWTYPE;
    v_id    numeric;
    v_seed  numeric := (p_br || '0000000')::numeric;
    v_trn   numeric;
BEGIN
    SELECT led_id INTO v_id FROM fin_ledger
     WHERE brcode = p_br AND upper(trim(led_name)) = p_name AND NOT led_delete
     ORDER BY led_id LIMIT 1;
    IF FOUND THEN
        RAISE NOTICE 'Branch %: ledger % "%" already exists', p_br, v_id, p_name;
        RETURN v_id;
    END IF;

    SELECT * INTO t FROM fin_ledger
     WHERE brcode = p_br AND upper(trim(led_name)) = p_template AND NOT led_delete
     ORDER BY led_id LIMIT 1;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Branch %: ledger "%" (the model for "%") was not found', p_br, p_template, p_name;
    END IF;

    SELECT greatest(coalesce(max(led_id), v_seed), v_seed) + 1 INTO v_id FROM fin_ledger WHERE brcode = p_br;
    IF v_id > v_seed + 9999999 OR EXISTS (SELECT 1 FROM fin_ledger WHERE led_id = v_id) THEN
        RAISE EXCEPTION 'Branch %: cannot allocate ledger id % for "%"', p_br, v_id, p_name;
    END IF;

    INSERT INTO fin_ledger (led_id, led_no, led_name, led_desc, grp_id, subgrp_id, led_ob, led_ob_date, led_tot_rpt,
                            led_tot_pmt, led_mapped, led_realnominal, led_type, led_sundry_type, led_glavailable, led_cb,
                            led_slno, usr_id, yr_id, led_delete, brcode)
    VALUES (v_id, NULL, p_name, p_name, t.grp_id, t.subgrp_id, 0, NULL, 0,
            0, false, t.led_realnominal, t.led_type, t.led_sundry_type, t.led_glavailable, 0,
            (SELECT coalesce(max(led_slno), 0) + 1 FROM fin_ledger WHERE brcode = p_br), t.usr_id,
            coalesce((SELECT max(yr_id) FROM fin_yr_master WHERE brcode = p_br), t.yr_id), false, p_br);

    SELECT greatest(coalesce(max(trn_id), v_seed), v_seed) INTO v_trn FROM fin_ledger_trn WHERE brcode = p_br;
    INSERT INTO fin_ledger_trn (trn_id, led_id, ob_amt, tot_rpt_amt, tot_pmt_amt, cb_amt, usr_id, yr_id,
                                ledgertrn_delete, brcode)
    SELECT v_trn + row_number() OVER (ORDER BY y.yr_id), v_id, 0, 0, 0, 0, t.usr_id, y.yr_id, false, p_br
      FROM fin_yr_master y
     WHERE y.brcode = p_br;

    RAISE NOTICE 'Branch %: created ledger % "%"', p_br, v_id, p_name;
    RETURN v_id;
END $$;

DO $$
DECLARE
    b         record;
    v_dep     numeric;
    v_int     numeric;
    v_rent    numeric;
    v_scheme  bigint;
    v_tmpl    termdeposit_schemes%ROWTYPE;
    v_set     locker_settings%ROWTYPE;
BEGIN
    FOR b IN SELECT DISTINCT brcode FROM gen_bank_name WHERE bank_type = 3 AND brcode IS NOT NULL ORDER BY brcode LOOP
        v_dep  := pg_temp.locker_ledger(b.brcode, 'LOCKER DEPOSIT', 'STAFF SECURITY DEPOSIT');
        v_int  := pg_temp.locker_ledger(b.brcode, 'INTEREST PAID ON LOCKER DEPOSIT', 'INTEREST PAID ON SECURITY DEPOSIT');
        v_rent := pg_temp.locker_ledger(b.brcode, 'LOCKER RENT RECEIVED', 'MISC INCOME - OTHER ITEMS');

        -- Scheme: the branch's own type L scheme. Its id follows the branch's scheme numbering: 60001 where the
        -- branch's schemes have plain ids (30001, 40001), else the branch code + 0060001 (14290060001).
        SELECT tdscheme_id INTO v_scheme FROM termdeposit_schemes
         WHERE brcode = b.brcode AND tdschemetype = 'L' AND NOT tdscheme_delete
         ORDER BY tdscheme_id LIMIT 1;
        IF FOUND THEN
            RAISE NOTICE 'Branch %: locker scheme % already exists (left unchanged)', b.brcode, v_scheme;
        ELSE
            SELECT * INTO v_tmpl FROM termdeposit_schemes
             WHERE brcode = b.brcode AND NOT tdscheme_delete
             ORDER BY (tdschemetype = 'S') DESC, tdscheme_id LIMIT 1;
            IF NOT FOUND THEN
                RAISE EXCEPTION 'Branch %: has no term-deposit scheme to take the user and year from', b.brcode;
            END IF;
            v_scheme := CASE WHEN (SELECT min(tdscheme_id) FROM termdeposit_schemes WHERE brcode = b.brcode) < 1000000
                             THEN 60001 ELSE (b.brcode || '0060001')::bigint END;
            IF EXISTS (SELECT 1 FROM termdeposit_schemes WHERE tdscheme_id = v_scheme) THEN
                RAISE EXCEPTION 'Branch %: scheme id % is already taken by another scheme', b.brcode, v_scheme;
            END IF;
            INSERT INTO termdeposit_schemes (tdscheme_id, tdscheme_name, minimumperiod, maximumperiod, periodtype,
                                             tdschemetype, led_id, intled_id, piled_id, tdscheme_delete, usr_id,
                                             yr_id, brcode)
            VALUES (v_scheme, 'Locker Deposit', 1, 400, 'M', 'L', v_dep, v_int, 0, false, v_tmpl.usr_id,
                    v_tmpl.yr_id, b.brcode);
            RAISE NOTICE 'Branch %: created locker scheme %', b.brcode, v_scheme;
        END IF;

        -- Settings: one row per branch; its rent ledger must be a ledger of the branch.
        SELECT * INTO v_set FROM locker_settings WHERE brcode = b.brcode ORDER BY id LIMIT 1;
        IF NOT FOUND THEN
            INSERT INTO locker_settings (id, rent_cycle, grace_days, penalty_type, rent_ledger_id, brcode, created_by,
                                         created_at)
            VALUES ((SELECT coalesce(max(id), 0) + 1 FROM locker_settings), 'ANNIVERSARY', 30, 'INTEREST', v_rent,
                    b.brcode, (b.brcode || '0000001')::numeric, current_date);
            RAISE NOTICE 'Branch %: created locker settings with rent ledger %', b.brcode, v_rent;
        ELSIF NOT EXISTS (SELECT 1 FROM fin_ledger
                           WHERE led_id = v_set.rent_ledger_id AND brcode = b.brcode AND NOT led_delete) THEN
            UPDATE locker_settings SET rent_ledger_id = v_rent WHERE id = v_set.id;
            RAISE NOTICE 'Branch %: locker settings % rent ledger % (missing) -> %', b.brcode, v_set.id,
                v_set.rent_ledger_id, v_rent;
        ELSE
            RAISE NOTICE 'Branch %: locker settings % already use rent ledger %', b.brcode, v_set.id,
                v_set.rent_ledger_id;
        END IF;
    END LOOP;

    PERFORM setval(pg_get_serial_sequence('locker_settings', 'id'), (SELECT max(id) FROM locker_settings));
END $$;

COMMIT;

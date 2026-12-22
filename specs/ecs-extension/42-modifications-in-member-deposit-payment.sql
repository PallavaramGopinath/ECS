-- Spec 42 §7: add the member's share of FWD interest to the seven posted cancellations of 25-11-2026 (branch 1429).
-- Run once on the ECS database, with the application stopped, after taking a backup.
-- Per voucher: two fin_voucher_trn rows (FWD receipt and payment), one deposit_trn row, and the new voc_amt.
-- A corrected voucher is skipped, so a second run changes nothing. If any voucher is missing or differs from the
-- expected figures, the script stops and nothing is saved.
\set ON_ERROR_STOP on

BEGIN;

LOCK TABLE fin_voucher, fin_voucher_trn, deposit_trn IN SHARE ROW EXCLUSIVE MODE;

DO $$
DECLARE
    c_branch   CONSTANT varchar := '1429';
    c_fwd      CONSTANT numeric := 14290000028;   -- FWD SUBSCRIPTION
    c_fws      CONSTANT numeric := 14290000029;   -- FWD SCHCEME
    c_interest CONSTANT numeric := 14290000067;   -- INTEREST PAID ON FWD
    c_deposit  CONSTANT integer := 1429000002;    -- FAMILY WELFARE DEPOSIT
    c_low      CONSTANT numeric := 14290000000;   -- id range of the branch
    c_high     CONSTANT numeric := 14299999999;
    r record;
    v_head fin_voucher%ROWTYPE;
    v_fwd  fin_voucher_trn%ROWTYPE;
    v_int  deposit_trn%ROWTYPE;
    v_share double precision;
    v_interest double precision;
    v_scheme double precision;
    v_receipts double precision;
    v_payments double precision;
    v_lines integer;
    v_rows integer;
    v_line_id numeric;
    v_trn_id numeric;
    v_slno integer;
    v_done integer := 0;
BEGIN
    FOR r IN
        SELECT * FROM (VALUES
            (14290010150::numeric, 943::double precision, 472::double precision, 162092::double precision),
            (14290010151, 579, 290, 84548),
            (14290010152, 1822, 911, 306222),
            (14290010153, 251, 126, 73351),
            (14290010154, 166, 83, 24398),
            (14290010155, 111, 56, 17911),
            (14290010156, 111, 56, 17208)
        ) AS x(voc_id, interest, scheme, amount) ORDER BY voc_id
    LOOP
        v_share := r.interest - r.scheme;

        SELECT * INTO v_head FROM fin_voucher
         WHERE voc_id = r.voc_id AND brcode = c_branch AND NOT voc_delete AND voc_status = 'V'
           AND voc_date = DATE '2026-11-25';
        IF NOT FOUND THEN
            RAISE EXCEPTION 'Voucher %: not found as a valid voucher of 25-11-2026.', r.voc_id;
        END IF;

        SELECT coalesce(sum(voc_pmt) FILTER (WHERE led_id = c_interest), 0),
               coalesce(sum(voc_rpt) FILTER (WHERE led_id = c_fws), 0),
               coalesce(sum(voc_rpt), 0), coalesce(sum(voc_pmt), 0),
               count(*) FILTER (WHERE led_id = c_fwd AND voc_rpt <> 0)
          INTO v_interest, v_scheme, v_receipts, v_payments, v_lines
          FROM fin_voucher_trn
         WHERE voc_id = r.voc_id AND brcode = c_branch AND NOT finvoctr_delete AND voc_status = 'V';
        SELECT count(*) INTO v_rows FROM deposit_trn
         WHERE voc_id = r.voc_id AND brcode = c_branch AND is_active AND deposit_id = c_deposit AND receipt_amount <> 0;

        IF v_interest <> r.interest OR v_scheme <> r.scheme THEN
            RAISE EXCEPTION 'Voucher %: FWD interest % and FWS % differ from the expected % and %.',
                r.voc_id, v_interest, v_scheme, r.interest, r.scheme;
        END IF;

        IF v_lines = 1 AND v_rows = 1 AND v_head.voc_amt = r.amount + v_share
           AND v_receipts = r.amount + v_share AND v_payments = r.amount + v_share THEN
            RAISE NOTICE 'Voucher %: already corrected, skipped.', r.voc_id;
            CONTINUE;
        END IF;
        IF v_lines <> 0 OR v_rows <> 0 OR v_head.voc_amt <> r.amount
           OR v_receipts <> r.amount OR v_payments <> r.amount THEN
            RAISE EXCEPTION 'Voucher %: amounts differ from the expected uncorrected voucher. Review it by hand.', r.voc_id;
        END IF;

        -- The FWD balance line and the FWD interest row supply the member, year, user and narration.
        SELECT * INTO STRICT v_fwd FROM fin_voucher_trn
         WHERE voc_id = r.voc_id AND brcode = c_branch AND NOT finvoctr_delete AND led_id = c_fwd;
        SELECT * INTO STRICT v_int FROM deposit_trn
         WHERE voc_id = r.voc_id AND brcode = c_branch AND is_active AND deposit_id = c_deposit AND status = 'I';
        IF v_fwd.mem_id <> v_head.mem_id OR v_int.mem_id <> v_head.mem_id THEN
            RAISE EXCEPTION 'Voucher %: the member differs between its rows.', r.voc_id;
        END IF;

        SELECT max(voc_trn_id) INTO v_line_id FROM fin_voucher_trn WHERE voc_trn_id BETWEEN c_low AND c_high;
        SELECT max(trn_id) INTO v_trn_id FROM deposit_trn WHERE trn_id BETWEEN c_low AND c_high;
        SELECT max(trn_slno) INTO v_slno FROM deposit_trn
         WHERE brcode = c_branch AND mem_id = v_int.mem_id AND deposit_id = c_deposit;

        v_fwd.voc_trn_id := v_line_id + 1;
        v_fwd.voc_rpt := v_share;
        v_fwd.voc_pmt := 0;
        v_fwd.description := 'FWD interest to deposit';
        INSERT INTO fin_voucher_trn SELECT v_fwd.*;

        v_fwd.voc_trn_id := v_line_id + 2;
        v_fwd.voc_rpt := 0;
        v_fwd.voc_pmt := v_share;
        v_fwd.description := 'FWD interest to member';
        INSERT INTO fin_voucher_trn SELECT v_fwd.*;

        v_int.trn_id := v_trn_id + 1;
        v_int.trn_slno := v_slno + 1;
        v_int.status := 'P';
        v_int.receipt_amount := v_share;
        v_int.paid_amount := v_share;
        v_int.interest_calculated_amount := 0;
        v_int.interest_calculated_date := NULL;
        v_int.interest_paid_amount := 0;
        INSERT INTO deposit_trn SELECT v_int.*;

        UPDATE fin_voucher SET voc_amt = r.amount + v_share WHERE voc_id = r.voc_id AND brcode = c_branch;

        v_done := v_done + 1;
        RAISE NOTICE 'Voucher %: added %, new total %.', r.voc_id, v_share, r.amount + v_share;
    END LOOP;
    RAISE NOTICE '% voucher(s) corrected.', v_done;
END $$;

-- Every row must show receipts = payments = voc_amt.
SELECT f.voc_id, f.voc_amt, sum(t.voc_rpt) AS receipts, sum(t.voc_pmt) AS payments,
       sum(t.voc_rpt) FILTER (WHERE t.led_id = 14290000028) AS fwd_receipt,
       sum(t.voc_pmt) FILTER (WHERE t.led_id = 14290000028) AS fwd_payment
  FROM fin_voucher f JOIN fin_voucher_trn t ON t.voc_id = f.voc_id AND t.brcode = f.brcode AND NOT t.finvoctr_delete
 WHERE f.brcode = '1429' AND f.voc_id BETWEEN 14290010150 AND 14290010156
 GROUP BY f.voc_id, f.voc_amt ORDER BY f.voc_id;

COMMIT;

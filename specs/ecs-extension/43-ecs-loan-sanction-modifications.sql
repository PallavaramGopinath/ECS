-- Spec 43: ledgers offered for manual deduction on ECS Loan Sanction, and the setup page's menu row.
-- Additive and rerunnable. Run on every ECS database BEFORE deploying the code. Posts nothing to the books.
-- A rerun adds only missing rows; it never switches an inactive deduction back on.
BEGIN;
SET LOCAL lock_timeout = '5s';

CREATE TABLE IF NOT EXISTS public.loan_sanction_deductions (
    id numeric PRIMARY KEY,
    ledger_id numeric NOT NULL,
    deduct_from varchar(1) NOT NULL,
    is_active boolean NOT NULL DEFAULT true,
    brcode varchar(11) NOT NULL,
    usr_id numeric NOT NULL DEFAULT 0,
    yr_id numeric NOT NULL DEFAULT 0,
    CONSTRAINT ck_loan_sanction_deductions_from CHECK (deduct_from IN ('M', 'S')),
    CONSTRAINT uq_loan_sanction_deductions UNIQUE (brcode, ledger_id, deduct_from)
);
COMMENT ON COLUMN public.loan_sanction_deductions.deduct_from IS 'M = member (borrower), S = surety member';

-- Starting rows for every ECS branch that has the ledgers.
LOCK TABLE public.loan_sanction_deductions IN SHARE ROW EXCLUSIVE MODE;
WITH branches AS (
    SELECT DISTINCT brcode FROM public.gen_bank_name WHERE bank_type = 3 AND brcode ~ '^[0-9]{4,5}$'
), wanted AS (
    SELECT g.brcode, l.led_id, f.deduct_from
    FROM branches b
    JOIN public.map_general g ON g.brcode = b.brcode
    JOIN public.fin_ledger l ON l.brcode = g.brcode AND l.led_id = g.sharecapital_led_id AND NOT l.led_delete
    CROSS JOIN (VALUES ('M'), ('S')) f(deduct_from)
    UNION
    SELECT l.brcode, l.led_id, 'M'
    FROM branches b
    JOIN public.fin_ledger l ON l.brcode = b.brcode AND NOT l.led_delete
    WHERE upper(trim(l.led_name)) IN ('SALE OF BOOKS AND FORMS', 'ENTRANCE FEES')
), missing AS (
    SELECT w.* FROM wanted w
    WHERE NOT EXISTS (SELECT 1 FROM public.loan_sanction_deductions d
                      WHERE d.brcode = w.brcode AND d.ledger_id = w.led_id AND d.deduct_from = w.deduct_from)
)
INSERT INTO public.loan_sanction_deductions (id, ledger_id, deduct_from, brcode)
SELECT COALESCE((SELECT max(d.id) FROM public.loan_sanction_deductions d
                 WHERE d.id BETWEEN m.brcode::numeric * 10000000 AND m.brcode::numeric * 10000000 + 9999999),
                m.brcode::numeric * 10000000)
       + row_number() OVER (PARTITION BY m.brcode ORDER BY m.led_id, m.deduct_from),
       m.led_id, m.deduct_from, m.brcode
FROM missing m;

-- Administration -> Products is a shared catalogue; the application hides this link for non-ECS branches.
LOCK TABLE public.menu_forms IN SHARE ROW EXCLUSIVE MODE;
INSERT INTO public.menu_forms (form_id, submenu_id, form_menu, form_name, form_delete, brcode, voc_status, form_icon)
SELECT (SELECT COALESCE(max(form_id), 0) FROM public.menu_forms) + row_number() OVER (ORDER BY s.submenu_id),
       s.submenu_id, 'ECS Loan Sanction Deductions', 'ecs-loan-sanction-deductions', false, s.brcode, 'V', 'bi bi-list-check'
FROM public.menu_main m
JOIN public.menu_sub s ON s.menu_id = m.menu_id
WHERE lower(trim(m.menu_name)) = 'administration' AND lower(trim(s.submenu_name)) = 'products'
  AND NOT m.menu_delete AND m.voc_status = 'V' AND NOT s.submenu_delete AND s.voc_status = 'V'
  AND NOT EXISTS (SELECT 1 FROM public.menu_forms f
                  WHERE f.submenu_id = s.submenu_id AND trim(f.form_name) = 'ecs-loan-sanction-deductions');

COMMIT;

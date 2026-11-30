-- Seed the TVS retirement age for ECS loan sanction. The other numeric and
-- Boolean settings are required by the schema. Zero denotes an unconfigured
-- ledger or amount. Keep member-number lookup as the first choice.
BEGIN;
SET LOCAL lock_timeout = '5s';
-- brcode has no unique constraint on this table.
LOCK TABLE public.map_general IN SHARE ROW EXCLUSIVE MODE;

INSERT INTO public.map_general (
    id, society_id, brcode, tsisretirementageinmonths, ismemno,
    sharecapital_led_id, dividend_led_id, cash_led_id, sf_code, sc_code, st_code,
    fd_led_id, fd_int_led_id, fd_excess_intpaid_id, rd_led_id, rd_int_led_id, rd_pi_led_id,
    ctc_dueby_led_id, maxloanlimit, thriftdeposit_dmid, familywelfareschemeled_id,
    familywelfaredepsitdm_id, mininstalmentsforloan, jl_minimum_days,
    fdautorenewal, fdrenewalperiod, demandrestrictedamount, isnewmodeforchequerpt,
    isfdintcalconmonthbasis, sharecapitalpercentageonloanos, appraisal_fee_led_id,
    bank_charges_led_id, service_tax_led_id
)
SELECT b.bank_id, 1429, b.brcode, 696, true,
       0, 0, 0, 0, 0, 0,
       0, 0, 0, 0, 0, 0,
       0, 0, 0, 0,
       0, 0, 0,
       false, 0, 0, false,
       false, 0, 0,
       0, 0
FROM public.gen_bank_name b
WHERE b.brcode = '1429' AND b.bank_type = 3
  AND NOT EXISTS (SELECT 1 FROM public.map_general WHERE brcode = b.brcode);

COMMIT;

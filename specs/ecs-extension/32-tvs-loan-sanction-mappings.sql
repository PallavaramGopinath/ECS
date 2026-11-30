-- TVS_ForTesting.mdb, Map_Fin: share capital ledger 24, thrift deposit 1,
-- family welfare deposit 2, maximum loan limit 1,500,000.
-- Fill only unset sanction fields on the existing TVS retirement-age mapping.
BEGIN;
SET LOCAL lock_timeout = '5s';

DO $$
BEGIN
    IF (SELECT count(*) FROM public.map_general WHERE brcode = '1429') <> 1
       OR NOT EXISTS (SELECT 1 FROM public.gen_bank_name WHERE brcode = '1429' AND bank_type = 3)
       OR NOT EXISTS (SELECT 1 FROM public.fin_ledger WHERE brcode = '1429' AND led_id = 14290000024)
       OR (SELECT count(*) FROM public.deposit_masters WHERE brcode = '1429' AND is_active
           AND deposit_id IN (1429000001, 1429000002)) <> 2 THEN
        RAISE EXCEPTION 'TVS branch mapping or imported share/deposit accounts missing';
    END IF;
END $$;

UPDATE public.map_general
SET sharecapital_led_id = CASE WHEN sharecapital_led_id = 0 THEN 14290000024 ELSE sharecapital_led_id END,
    thriftdeposit_dmid = CASE WHEN thriftdeposit_dmid = 0 THEN 1429000001 ELSE thriftdeposit_dmid END,
    familywelfaredepsitdm_id = CASE WHEN familywelfaredepsitdm_id = 0 THEN 1429000002 ELSE familywelfaredepsitdm_id END,
    maxloanlimit = CASE WHEN maxloanlimit = 0 THEN 1500000 ELSE maxloanlimit END
WHERE brcode = '1429' AND (sharecapital_led_id = 0 OR thriftdeposit_dmid = 0
    OR familywelfaredepsitdm_id = 0 OR maxloanlimit = 0);

COMMIT;

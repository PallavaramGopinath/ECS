-- Let a member close the same locker more than once (specs/lockers/02-locker-closure.md §9.3).
--
-- locker_allotments had UNIQUE (customer_id, locker_id, status). That allows one Active row per member and locker,
-- which is right, but also only one Closed row: a member who closed a locker, took it again and closes it again
-- could not be saved. And it never stopped two different members from holding the same locker at once.
--
-- This replaces it with the rule that matters: at most one Active allotment per locker. Closed rows are unlimited.
-- Locker ids are unique across branches (branch code + running number), so locker_id alone is the key.
--
-- Safe on every database, PCARDB included: it only relaxes the old key and adds a rule that existing data and the
-- code already follow. It refuses (and changes nothing) if some locker has two Active allotments today.
-- Idempotent. Run it on each database; the app works with or without it (the closure check reads which rule is in
-- place).

BEGIN;

LOCK TABLE locker_allotments IN SHARE ROW EXCLUSIVE MODE;

DO $$
DECLARE
    v_dups text;
BEGIN
    SELECT string_agg(locker_id::text || ' (' || n || ')', ', ' ORDER BY locker_id) INTO v_dups
      FROM (SELECT locker_id, count(*) AS n FROM locker_allotments
             WHERE status = 'Active' GROUP BY locker_id HAVING count(*) > 1) d;
    IF v_dups IS NOT NULL THEN
        RAISE EXCEPTION 'These lockers have more than one Active allotment: %. Close or correct them first.', v_dups;
    END IF;
END $$;

ALTER TABLE locker_allotments DROP CONSTRAINT IF EXISTS locker_allotments_customer_id_locker_id_status_key;

CREATE UNIQUE INDEX IF NOT EXISTS locker_allotments_one_active
    ON locker_allotments (locker_id) WHERE status = 'Active';

COMMIT;

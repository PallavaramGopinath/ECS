-- Spec 45 §4: the Maker's own voucher narration. NULL means the default narration.
-- Additive and idempotent. Run on EVERY database, PCARDB included, BEFORE deploying the code:
-- the entities map this column, so every staging query fails without it.
BEGIN;
ALTER TABLE staging_details ADD COLUMN IF NOT EXISTS narration varchar(100);
ALTER TABLE staging_history ADD COLUMN IF NOT EXISTS narration varchar(100);
COMMIT;

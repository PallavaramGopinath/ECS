-- Locker Master (/locker-master): point menu_forms row 11005015 (Administration > Masters) at the page.
-- Idempotent. Apply to each deployed database. No locker table schema changes are required.
BEGIN;
UPDATE menu_forms
   SET form_menu = 'Locker Master', form_name = 'locker-master', form_delete = false, voc_status = 'V'
 WHERE form_id = 11005015;
COMMIT;

-- Reference Masters (/refer-data), replacing the existing Master Data Setup placeholder.
-- Idempotent. Apply to each deployed database. No refer_data schema changes are required.
BEGIN;
UPDATE menu_forms
   SET form_name = 'refer-data', form_delete = false, voc_status = 'V', form_icon = 'bi bi-list-ul'
 WHERE form_id = 11005014;
COMMIT;

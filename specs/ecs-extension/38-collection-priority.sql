-- Existing Admin menu placeholder requested for Collection Priorities.
-- No priority data or table schema is changed. Run on each database containing this menu row.
UPDATE menu_sub
   SET form_name = 'collection-priority', submenu_delete = false, voc_status = 'V'
 WHERE submenu_id = 11005075;

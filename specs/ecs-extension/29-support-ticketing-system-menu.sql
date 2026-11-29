-- Review menu IDs and target database before applying. Support desk visibility is role based.
-- All authenticated users reach My tickets from the persistent help icon in NavMenu.
BEGIN;
LOCK TABLE menu_main, menu_sub, menu_forms IN SHARE ROW EXCLUSIVE MODE;
DO $$
DECLARE
    desk_main integer;
    desk_sub integer;
BEGIN
    SELECT menu_id INTO desk_main FROM menu_main
    WHERE menu_name = 'Support desk' AND role = 'SupportAgent' ORDER BY menu_id LIMIT 1;
    IF desk_main IS NULL THEN
        SELECT coalesce(max(menu_id), 0) + 1 INTO desk_main FROM menu_main;
        INSERT INTO menu_main (menu_id, menu_name, menu_delete, brcode, voc_status, menu_icon, role)
        VALUES (desk_main, 'Support desk', false, NULL, 'V', 'bi bi-headset', 'SupportAgent');
    END IF;
    UPDATE menu_main SET menu_delete = false, voc_status = 'V' WHERE menu_id = desk_main;
    SELECT submenu_id INTO desk_sub FROM menu_sub WHERE menu_id = desk_main
        AND submenu_name = 'Queue' ORDER BY submenu_id LIMIT 1;
    IF desk_sub IS NULL THEN
        SELECT coalesce(max(submenu_id), 0) + 1 INTO desk_sub FROM menu_sub;
        INSERT INTO menu_sub (submenu_id, menu_id, submenu_name, form_name,
                              submenu_delete, brcode, voc_status, submenu_icon)
        VALUES (desk_sub, desk_main, 'Queue', 'support-queue', false, NULL, 'V', 'bi bi-inbox');
    END IF;
    UPDATE menu_sub SET submenu_delete = false, voc_status = 'V' WHERE submenu_id = desk_sub;
    IF NOT EXISTS (SELECT 1 FROM menu_forms WHERE submenu_id = desk_sub AND form_name = 'support-queue') THEN
        INSERT INTO menu_forms (form_id, submenu_id, form_menu, form_name, form_delete, brcode, voc_status, form_icon)
        VALUES ((SELECT coalesce(max(form_id), 0) + 1 FROM menu_forms), desk_sub,
                'Support queue', 'support-queue', false, NULL, 'V', 'bi bi-inbox');
    END IF;
    UPDATE menu_forms SET form_delete = false, voc_status = 'V'
    WHERE submenu_id = desk_sub AND form_name = 'support-queue';
END $$;
COMMIT;

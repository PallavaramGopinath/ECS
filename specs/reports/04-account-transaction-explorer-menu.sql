-- Add the enquiry to each current or legacy Reports module. Safe to run again.
DO $$
DECLARE
    parent record;
BEGIN
    LOCK TABLE menu_sub IN SHARE ROW EXCLUSIVE MODE;
    FOR parent IN SELECT menu_id, brcode FROM menu_main
                  WHERE lower(trim(menu_name)) IN ('reports & enquiry', 'reports')
                    AND NOT menu_delete AND voc_status = 'V'
    LOOP
        UPDATE menu_sub SET submenu_name = 'Account Transaction Explorer',
               submenu_delete = false, voc_status = 'V'
         WHERE menu_id = parent.menu_id AND brcode IS NOT DISTINCT FROM parent.brcode
           AND form_name = 'account-transaction-explorer';
        IF NOT FOUND THEN
            INSERT INTO menu_sub (submenu_id, menu_id, brcode, submenu_name, form_name,
                                  submenu_delete, voc_status, submenu_icon)
            SELECT coalesce(max(submenu_id), 0) + 1, parent.menu_id, parent.brcode,
                   'Account Transaction Explorer', 'account-transaction-explorer',
                   false, 'V', 'bi bi-search' FROM menu_sub;
        END IF;
    END LOOP;
END $$;

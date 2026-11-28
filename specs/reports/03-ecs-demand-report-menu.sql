-- Run once per ECS database after deploying /reports-demand. Safe to rerun.
-- The report reads saved ECS demand rows; no reports_master or schema change is needed.
DO $$
DECLARE
    r record;
    next_id numeric;
BEGIN
    FOR r IN SELECT m.menu_id, m.brcode
               FROM menu_main m
               JOIN gen_bank_name b ON b.brcode = m.brcode
              WHERE trim(m.menu_name) = 'Reports' AND NOT m.menu_delete
                AND m.voc_status = 'V' AND b.bank_type = 3
    LOOP
        UPDATE menu_sub
           SET form_name = 'reports-demand', submenu_delete = false, voc_status = 'V'
         WHERE menu_id = r.menu_id AND trim(submenu_name) = 'Demand Reports';

        IF NOT EXISTS (SELECT 1 FROM menu_sub
                        WHERE menu_id = r.menu_id AND trim(form_name) = 'reports-demand') THEN
            SELECT coalesce(max(submenu_id), 0) + 1 INTO next_id
              FROM menu_sub WHERE brcode IS NOT DISTINCT FROM r.brcode;
            INSERT INTO menu_sub (submenu_id, menu_id, submenu_name, form_name,
                                  submenu_delete, brcode, voc_status, submenu_icon)
            VALUES (next_id, r.menu_id, 'Demand Reports', 'reports-demand',
                    false, r.brcode, 'V', 'oi oi-document');
        END IF;
    END LOOP;
END $$;

-- Point the existing Member Dashboard submenu or form at the portfolio.
-- Keep branch, role, ordering and visibility settings as configured.
BEGIN;
UPDATE menu_sub
SET submenu_name = 'Member Account Portfolio', form_name = 'member-account-portfolio'
WHERE lower(trim(submenu_name)) IN ('member dashboard', 'member account portfolio')
  AND replace(lower(trim(form_name)), ' ', '-') IN ('under-development', 'member-dashboard', 'member-account-portfolio')
  AND (trim(submenu_name), trim(form_name)) IS DISTINCT FROM ('Member Account Portfolio', 'member-account-portfolio');

UPDATE menu_forms
SET form_menu = 'Member Account Portfolio', form_name = 'member-account-portfolio'
WHERE lower(trim(form_menu)) IN ('member dashboard', 'member account portfolio')
  AND replace(lower(trim(form_name)), ' ', '-') IN ('under-development', 'member-dashboard', 'member-account-portfolio')
  AND (trim(form_menu), trim(form_name)) IS DISTINCT FROM ('Member Account Portfolio', 'member-account-portfolio');
COMMIT;

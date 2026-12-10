-- Spec 38, setup-page phase. Apply externally to the database used by Infin8.Coapp.UI.
-- Additive and rerunnable. Does not seed participation, change mapping, or post to books.
-- The header distinguishes an intentionally empty selection from an unconfigured branch.
BEGIN;
SET LOCAL lock_timeout = '5s';

CREATE TABLE IF NOT EXISTS public.ecs_sharecapital_setup (
    scsetup_id numeric PRIMARY KEY,
    brcode varchar(11) NOT NULL UNIQUE,
    revision bigint NOT NULL DEFAULT 0 CHECK (revision >= 0),
    scsetup_delete boolean NOT NULL DEFAULT false,
    usr_id numeric NOT NULL,
    yr_id numeric NOT NULL,
    selection_date timestamp without time zone NOT NULL
);

CREATE TABLE IF NOT EXISTS public.ecs_sharecapital_loan_schemes (
    scselection_id numeric PRIMARY KEY,
    brcode varchar(11) NOT NULL,
    scheme_id bigint NOT NULL,
    isselected boolean NOT NULL DEFAULT false,
    scselection_delete boolean NOT NULL DEFAULT false,
    usr_id numeric NOT NULL,
    yr_id numeric NOT NULL,
    selection_date timestamp without time zone NOT NULL,
    CONSTRAINT uq_ecs_sharecapital_branch_scheme UNIQUE (brcode, scheme_id),
    CONSTRAINT ck_ecs_sharecapital_active_selection CHECK (NOT (isselected AND scselection_delete))
);

CREATE INDEX IF NOT EXISTS ix_ecs_sharecapital_selected_schemes
    ON public.ecs_sharecapital_loan_schemes (brcode, scheme_id)
    WHERE isselected AND NOT scselection_delete;

-- Null preserves historical sanctions; pending ECS sanctions must be refreshed before posting.
ALTER TABLE public.loan_sanction
    ADD COLUMN IF NOT EXISTS sharecapitalcalculationdata text;

-- Administration -> Products is an existing shared menu catalogue (currently branch 11005).
-- Keep its role and other entries intact. The handler hides this link for non-ECS branches;
-- the page/API enforce ECS and role permissions independently.
LOCK TABLE public.menu_forms IN SHARE ROW EXCLUSIVE MODE;
DO $$
DECLARE
    products record;
    found_products boolean := false;
    next_form_id integer;
BEGIN
    FOR products IN
        SELECT s.submenu_id, s.brcode
        FROM public.menu_main m
        JOIN public.menu_sub s ON s.menu_id = m.menu_id
        WHERE lower(trim(m.menu_name)) = 'administration'
          AND lower(trim(s.submenu_name)) = 'products'
          AND NOT m.menu_delete AND m.voc_status = 'V'
          AND NOT s.submenu_delete AND s.voc_status = 'V'
    LOOP
        found_products := true;
        IF NOT EXISTS (
            SELECT 1 FROM public.menu_forms f
            WHERE f.submenu_id = products.submenu_id
              AND trim(f.form_name) = 'ecs-sharecapital-loan-selection'
        ) THEN
            SELECT COALESCE(MAX(form_id), 0) + 1 INTO next_form_id FROM public.menu_forms;
            INSERT INTO public.menu_forms
                (form_id, submenu_id, form_menu, form_name, form_delete, brcode, voc_status, form_icon)
            VALUES (next_form_id, products.submenu_id, 'ECS Share Capital Loan Selection',
                    'ecs-sharecapital-loan-selection', false, products.brcode, 'V', 'bi bi-ui-checks-grid');
        ELSE
            UPDATE public.menu_forms
            SET form_menu = 'ECS Share Capital Loan Selection', form_delete = false,
                voc_status = 'V', form_icon = 'bi bi-ui-checks-grid'
            WHERE submenu_id = products.submenu_id
              AND trim(form_name) = 'ecs-sharecapital-loan-selection';
        END IF;
    END LOOP;
    IF NOT found_products THEN
        RAISE EXCEPTION 'Administration / Products menu group was not found; review the menu catalogue';
    END IF;
END $$;

COMMIT;

-- Spec 37 §4.1: the onboarding gate flag on the society master. Additive and idempotent; run it on every database.
--
-- Default true, so every existing society (live PCARDB banks, ECS branches 11005 and 1429) stays exactly as it is.
-- The platform's create-society step sets it to false for a new society; the onboarding commit sets it back to true.
-- Until then the society's users reach only /onboarding (Program.cs onboarding gate).
--
-- The application reads the column with plain SQL (OnboardingRepository), not through the Gen_Bank_Name entity,
-- and treats a database without it as "complete". Running this script is therefore safe before or after deploying.

alter table gen_bank_name
    add column if not exists is_onboarding_complete boolean not null default true;

-- To gate a society by hand (for example a test society), until the create-society step exists:
--   update gen_bank_name set is_onboarding_complete = false where brcode = '<BrCode>';

-- Spec 37 §15.1: onboarding staging. Nothing here is read by the rest of the application; uploads land in these tables
-- and only the commit (a later slice) copies them into the live tables. Ids are branch-scoped (BranchScopedId), allocated
-- by the application as MAX + 1 within brcode, like every other ECS table.

create table if not exists onb_session (
    onb_id            numeric(12)  primary key,
    brcode            varchar(10)  not null,
    cutover_date      timestamp    not null,
    position_date     timestamp    not null,
    yr_id             numeric(12)  not null,
    status            varchar(20)  not null default 'INVITED',
    created_by        numeric(12),
    created_at        timestamp    not null default now(),
    completed_by      numeric(12),
    completed_at      timestamp,
    decl_name         varchar(100),
    decl_designation  varchar(100),
    decl_at           timestamp,
    rule_overrides    jsonb
);
create unique index if not exists onb_session_brcode_ux on onb_session (brcode);

create table if not exists onb_upload (
    upload_id         numeric(12)  primary key,
    onb_id            numeric(12)  not null,
    brcode            varchar(10)  not null,
    workbook          varchar(20)  not null,
    template_version  varchar(20),
    file_name         varchar(260),
    file_sha256       varchar(64),
    file_bytes        bytea,
    sheet_columns     jsonb,
    uploaded_by       numeric(12),
    uploaded_at       timestamp    not null default now(),
    row_count         integer      not null default 0,
    error_count       integer      not null default 0,
    warning_count     integer      not null default 0,
    is_current        boolean      not null default true
);
create index if not exists onb_upload_onb_ix on onb_upload (brcode, onb_id, workbook, is_current);

-- onb_row and onb_issue are rewritten on every upload, so they are keyed by their parent rather than by a branch-scoped
-- running number, which would climb by thousands per upload.
create table if not exists onb_row (
    upload_id         numeric(12)  not null,
    sheet             varchar(10)  not null,
    excel_row         integer      not null,
    brcode            varchar(10)  not null,
    key_text          varchar(100),
    data              jsonb        not null,
    primary key (upload_id, sheet, excel_row)
);

create table if not exists onb_issue (
    onb_id            numeric(12)  not null,
    issue_no          integer      not null,
    upload_id         numeric(12),
    brcode            varchar(10)  not null,
    workbook          varchar(20),
    sheet             varchar(10),
    excel_row         integer,
    column_name       varchar(100),
    masked_value      varchar(200),
    severity          char(1)      not null,
    issue_code        varchar(20)  not null,
    message           text         not null,
    how_to_fix        text,
    ack_by            numeric(12),
    ack_at            timestamp,
    primary key (onb_id, issue_no)
);

create table if not exists onb_audit (
    audit_id          numeric(12)  primary key,
    onb_id            numeric(12)  not null,
    brcode            varchar(10)  not null,
    event             varchar(30)  not null,
    detail            text,
    usr_id            numeric(12),
    at                timestamp    not null default now()
);

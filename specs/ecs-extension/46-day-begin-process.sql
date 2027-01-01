-- Spec 46: who began and ended each business day, and when.
-- Idempotent. Run on every database before deploying the code. The code also works without it, but then nothing is logged.
CREATE TABLE IF NOT EXISTS business_day_log
(
    log_id        bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    brcode        text NOT NULL,
    calendar_date date NOT NULL,
    action        char(1) NOT NULL CHECK (action IN ('B', 'E')),   -- B = Day Begin, E = Day End
    usr_id        numeric NOT NULL,
    logged_at     timestamp without time zone NOT NULL DEFAULT localtimestamp
);
CREATE INDEX IF NOT EXISTS ix_business_day_log_branch_date ON business_day_log (brcode, calendar_date);

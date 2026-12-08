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

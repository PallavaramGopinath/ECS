# ECS locker setup: scheme and ledgers

Locker allotment (acc 55) opens the deposit as a term deposit under a locker scheme. It posts the deposit to that
scheme's ledger and the rent to the rent ledger in `locker_settings`. Closure (acc 57, spec 02) reverses both.
Until this setup, the ECS databases (`ECS`, `ecs_test`, `ecs_test2`) had none of it, so acc 55 could not be approved:

- **Scheme 60001:** missing. `case 55` hard-coded it.
- **Locker ledgers:** none.
- **Rent ledger:** `locker_settings` for 11005 pointed at `110050000436`, which does not exist. 1429 had no settings
  row at all.

## 1. One scheme per branch

`termdeposit_schemes` is keyed by `tdscheme_id` alone, and a scheme carries one branch's ledgers. Every ECS database
here holds two ECS branches, 11005 (MRF) and 1429 (LUCAS TVS), with their own ledgers and their own schemes:
11005 uses plain ids (30001, 40001) and 1429 uses prefixed ones (14290030001). A single 60001 would post one branch's
allotments to the other branch's ledger.

So `case 55` now opens the deposit under the **branch's own locker scheme**:
`TermDepositSchemeRepository.GetLockerDepositSchemeAsync(brCode)` returns the branch's first scheme of type `L`
(`LockerStatuses.DepositSchemeType`) that is not deleted. Failing that, it returns scheme 60001, whichever branch owns
it, which is what PCARDB databases such as `PNP_DB` rely on. They are therefore unchanged.

- **No scheme at all:** the approval refuses with *Locker N: this branch has no locker deposit scheme…*, sent to the
  Checker as an `EcsRecoveryException`. Before, it failed with the generic message.
- **No rent ledger:** `case 55` and `case 56` refuse rent when `locker_settings` gives no rent ledger (id 0).
- **Closure needs no change:** it reads the ledgers of the TD's own scheme (`GetSchemeLedgersAsync(dep.SchemeId)`), so
  it follows whatever scheme the allotment used.

## 2. Setup script

`specs/lockers/03-ecs-locker-setup.sql` sets up every ECS branch of a database (`gen_bank_name.bank_type = 3`). It
runs in one transaction under table locks and is idempotent.

| What | Rule |
|---|---|
| Ledgers | Three ledgers, each a copy of an existing branch ledger: **LOCKER DEPOSIT** takes the group and flags of STAFF SECURITY DEPOSIT (Deposits and Borrowings); **INTEREST PAID ON LOCKER DEPOSIT** those of INTEREST PAID ON SECURITY DEPOSIT (Interest Paid); **LOCKER RENT RECEIVED** those of MISC INCOME - OTHER ITEMS (Misc. Income). Id = branch MAX + 1; year = the branch's latest; one zero `fin_ledger_trn` row per financial year, as the General Ledger page adds. A ledger already there (same branch and name) is reused. |
| Scheme | **Locker Deposit**, type `L`, 1–400 months, on the deposit and interest ledgers; user and year taken from the branch's Security Deposit scheme. The id follows the branch's scheme numbering: **60001** for 11005, **14290060001** for 1429. A branch that already has a type `L` scheme is left alone. |
| Settings | A branch without a `locker_settings` row gets one: ANNIVERSARY, 30 grace days, INTEREST penalty (as 11005's) and the new rent ledger. A row whose rent ledger is missing from the branch is pointed at the new one. Any other row is left alone. |

The script stops (and rolls back) if a model ledger or a scheme id it needs is missing or taken.

## 3. Where it has been run

| Database | Status |
|---|---|
| `ecs_test` | Applied 18 December 2026, then run again with no change. 11005: ledgers `110050000159`–`161`, scheme 60001, settings 1 moved from `110050000436` to `110050000161`. 1429: ledgers `14290000185`–`187`, scheme `14290060001`, new settings row 3. |
| `ECS`, `ecs_test2` | **Not yet.** Run it once the code change above is deployed (see §4). |

## 4. Run it after the code, not before

Code without the per-branch lookup takes scheme 60001 for **every** branch. Once this script has made 60001 the 11005
scheme, such code would post a 1429 allotment's deposit to an 11005 ledger. Without the scheme, the same allotment
fails outright, which is safer. So on each database: deploy the code first, then run the script.

## 5. Not done

- **No live test:** an allotment and closure for 1429 were not run, because the test copy needs a captcha sign-in.
  Checked instead:
  - the build: 0 errors, and no warnings in the changed files;
  - the script, twice on `ecs_test`;
  - the rows it made: ledger groups, scheme ledgers, settings and the `fin_ledger_trn` rows per year.
- **No rent accrual** (spec 02 §9.2): `rent_cycle`, `grace_days` and `penalty_type` are written but nothing reads
  them.
- **The 11006 settings row** in these databases points at a ledger that does not exist either. 11006 is not a branch
  of these databases, so it is left alone.
- **`ecs_brochure`:** its scheme 60001 sits on 1429's Security Deposit ledgers (docs/brochure/README.md). The new
  lookup still uses it for 1429, because 1429 has no type `L` scheme there. Don't run the script on it: 11005's
  scheme id 60001 is taken, and the script would stop.

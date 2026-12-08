# 37 — ECS Society Onboarding: opening-position workbooks, tally against ledger openings, and the onboarding gate

> Status: **Draft** for review. Nothing here is implemented.
>
> - What it covers: how a new ECS society loads its opening position from Excel workbooks, how the system checks
>   every sub-ledger against the ledger opening balances, and how the society sees nothing but the onboarding wizard
>   until the figures tally.
> - Where to start reviewing: §18 lists the decisions proposed, §19 the points the reviewer must settle, and §20 the
>   items that are **not in the onboarding brief** but appear to be needed.
> - Related specs: `26-society-admin-email-onboarding.md`, `27-society-admin-onboarding.md` (the admin invite this
>   spec builds on), `28-user-management.md`, `12-ecs-demand-calculation.md`, `13-ecs-recovery-appropriation.md`,
>   `14`–`18` (RD and RD loan components), and `36-deposit-interest-calculation.md`.
> - Text in *italics* describes TSIS.

## 1. Purpose and scope

An ECS that moves to this application brings its books and registers with it. This spec defines four things:

- the **workbooks** the society fills, one per wizard step, with every sheet's columns, rules and target table;
- the **checks**: row checks, cross-sheet checks, and the tally of each sub-ledger total against the opening balance
  of its ledger;
- the **discrepancy report**, which is shown on screen and can be downloaded so the society can correct and re-upload;
- the **gate**: until onboarding is complete, the society's users get a minimal layout with the onboarding wizard
  and nothing else. Once every check passes, the society gets the full menu and dashboard.

### 1.1 Cut-over date and position date

| Term | Meaning |
|---|---|
| **Cut-over date (C)** | The first business day on which the society transacts in this application. Normally **1 April**; it may be the **1st of the current month**. |
| **Position date (P)** | C − 1 day: 31 March, or the last day of the previous month. Every balance in the workbooks is **as at the close of P**. |
| **Year of C** | The `fin_yr_master` row covering C. Ledger openings are loaded into this year. |

### 1.2 Joining on 1 April versus mid-year

| | Cut-over on 1 April | Cut-over on the 1st of another month |
|---|---|---|
| Ledger openings (sheet B1) | Balance-sheet ledgers only. Income and expenditure ledgers must be nil, because last year's result sits in the profit/appropriation ledger. | The trial balance as at P, **including year-to-date income and expenditure**, loaded as the year's opening. |
| Annual final accounts for the year of C | Produced by the application. | Annual **totals** come out right, because the year-to-date figures are in the openings. Month-wise registers, day books and ledger detail before C do not exist, so audit schedules for that year are prepared manually, as the brief says. |
| Member-wise registers (interest paid, dividend paid, interest certificates, IT reports) | Complete from C. | Only from C. Figures before C come from the old system (§20, item 17). |
| From the next financial year | Everything is available. | Everything is available. |

Most societies will therefore choose 1 April, as the brief expects.

### 1.3 Scope

- The workbooks carry the **opening position only**: balances, overdue amounts, amounts receivable and payable, and
  the "calculated up to" dates the application needs to carry on from P. Transaction history stays in the old system.
  This was decided by the reviewer.
- **Masters** (chart of accounts, loan and deposit schemes, interest rates, pay offices, settings) are uploaded by the
  society in a **Setup** workbook, the wizard's first step. Technical rule columns come pre-filled from an ECS default
  and only the platform team can change them. This was also decided by the reviewer.
- Out of scope:
  - member photos and signatures (§19, P9);
  - jewel loans (not an ECS product in this application);
  - lockers;
  - SB accounts (`mem_trn` type 7).

### 1.4 Where each item of the brief lands

| Brief item | Sheet(s) | Tally rule (§13.2) |
|---|---|---|
| 1.1 Member KYC data | M1 | — |
| 1.2 Share capital, suspense payable/receivable, dividend payable | M2, M4, M3a/M3b | R1, R3, R2 |
| 1.3 Thrift deposit, interest payable | M5, M6a/M6b | R4, R5 |
| 1.4 Family welfare deposit, interest payable | M5, M6a/M6b | R4, R5 |
| 2.1 Loan details | L1 | R6 |
| 2.2 Interest receivable | L1 | R7, R8 |
| 3.1–3.2 Fixed deposits, interest payable | T1, T3 | R9, R10 |
| 3.3 Loans on FD, interest receivable | T4, T5 | R6, R7 |
| 3.4–3.5 Recurring deposits, interest payable | T2, T3 | R9, R10 |
| 3.6 Loans on RD, interest receivable | T4, T5 | R6, R7 |
| 4.1 Employee details | E1 | — |
| 4.2 Employee payroll | E2 (+ Setup S11a/S11b) | — |
| 4.3 Employee provident fund | E3 | R11, R12 |
| 4.4 Employee loans, interest receivable | E4 | R6, R7 |
| 4.5 Employee suspense accounts | E5 | R13 |
| 5.1 Ledger details | S1, S2 | — |
| 5.2 Opening balance for all ledgers | B1 | R14 |
| 6 Tally with ledger openings | — | §13 |

## 2. What exists today

### 2.1 The admin invite and first login (spec 27)

**Platform page.** `Pages/SocietyAdminOnboarding.razor` (`/society-admin-onboarding`, role `PlatformOnboarding`) and
`SocietyOnboardingController` (`api/society-onboarding/*`) send the first Admin's credentials by e-mail. Send:

- creates user `ecs-{societyId}` with role Admin;
- sets a random password (24 random bytes in base64 plus `aA1!`);
- sets `users.must_change_password = true` and a 2-day `invitation_expires_at`.

**The first-login gate already exists.**

- *Server.* `Infin8.Coapp.UI/Program.cs:359-374` re-reads the user row on every request. While
  `Must_Change_Password` is set, it lets through only `/change-password`, `api/Auth/change-password|me|logout` and the
  static asset paths. Other `/api` calls get 403 and other pages redirect.
- *Client.* `Login.razor` navigates to `/change-password`.
- *After the change.* `AuthController.ChangePassword` clears the flag, rotates `security_stamp` and sends the user back
  to `/login`.
- *Reuse.* This is the pattern the onboarding gate copies (§4).

Three things in today's flow block the brief:

| # | Problem | Where |
|---|---|---|
| 1 | Login fails with a 500 error for a society that has no `fin_yr_master` row or no `business_day` row with status N or B. `JwtAuthenticationHandler.AuthenticateAsync` calls `GetDayBeginInfo`, which throws. | `Repository/Concrete/FinYearMasterRepository.cs:51` |
| 2 | Review and send refuse a society with no `mem_master` rows ("No society data is loaded for this branch yet."). Onboarding is how those rows get loaded. | `UI/Controllers/SocietyOnboardingController.cs:167` |
| 3 | The login id is `ecs-{societyId}`. The brief wants the admin's e-mail address. | `SocietyOnboardingController.cs:149` |

No code creates a society's **first** financial year. `AccountsRepository.CreateNewFinancialYear` only rolls a year
forward, and `CalendarRepository.CreateCalendarYearAsync` needs the year to exist already.

### 2.2 Where the opening position lives

**Ledger openings.**

- *Table.* `fin_ledger_trn.ob_amt`, one row per ledger, year and branch.
- *Sign.* Signed in the ledger's natural direction: Dr is positive for Assets and Expenditure, Cr is positive for
  Liabilities and Income.
- *Readers.* They sum `ob_amt` per `led_id` (`AccountsRepository.StatementLedgers`), so a duplicate row doubles the
  opening.
- *Legacy fields.* `fin_ledger.led_ob` / `led_ob_date` are not read by anything.

**Sub-ledgers.** There are no opening rows; every balance is a sum of rows dated on or before a date.

| Position | Table and rule |
|---|---|
| Share capital | `mem_trn` `trn_type 3`, `led_id` = `map_general.sharecapital_led_id`; balance = Σ `rpt_amt` − Σ `pmt_amt` |
| Dividend payable | `mem_trn` `trn_type 3` with `pblemaster_id` → `mem_payable_master` (`pbletype 1`); pending = Σ `intcalc_amt` − Σ `intpaid_amt` per member and year. Paid from `map_general.dividend_led_id`. |
| Member suspense receivable / payable | `mem_trn` `trn_type 1` (Σ Pmt − Σ Rpt) / `trn_type 2` (Σ Rpt − Σ Pmt); the ledger must be in `map_suspenseaccounts` with `sus_type` 1 / 2 |
| Staff suspense receivable / payable | `mem_trn` `trn_type 5` / `6`, `sus_type` 5 / 6 |
| Thrift, family welfare and other member deposits | `deposit_trn` per (`mem_id`, `deposit_id`); balance = Σ `receipt_amount` − Σ `paid_amount`; arrear = Σ `demand_amount` − Σ `receipt_amount`. Types are in `deposit_masters`. Branch 11005 has three: 1 Thrift Deposit, 2 Family Welfare Fund, **3 Surety Relief Fund**. |
| Deposit interest payable | `deposit_trn.interest_calculated_amount` − `interest_paid_amount` on rows whose `pble_master_id` points to `mem_payable_master` `pbletype 2` (thrift) or `3` (family welfare) |
| Monthly deposit option | `deposit_options` (`deposit_id`, `mem_id`, `wef`, `option_amount`) |
| Loans | `loan_master` + `loan_disb` + `loan_roi` + `loan_inst` + `loan_trn`. Principal = Σ `disb_amt` − Σ `prlcoll_amt`; overdue = Σ `prl_dem` − Σ `prlcoll_amt`; interest = Σ `intcalc_amt` − Σ `intcoll_amt`; penal = Σ `picalc_amt` − Σ `picoll_amt`. New interest accrues from max(`intcalc_date`). `loan_type` 1 member, 3 FD loan, 4 RD loan, 5 staff. |
| FD / RD | `termdeposit_master` + `termdeposit_members` + `termdeposit_trn`. The type comes from `termdeposit_schemes.tdschemetype`: F fixed, C cash certificate, R recurring, S security deposit. |
| Liens | `lien` (one per loan) + `lien_trn` (one per pledged deposit) + `termdeposit_master.lienmarked` |
| Employees | `mem_master` with `membertype 4`, plus `emp_master` (same `mem_id`) |
| Pay structure | `pay_components`, `pay_component_assignments`, `pay_template` (ledgers, DA %, PF %) |
| Provident fund | `emp_pf`. The year-end writes rows with `status 'OB'`; balances are Σ contribution − Σ withdrawn for employee PF, VPF and society PF. |

**Opening-entry flags.** Every table has one: `member_oe`, `memtrn_oe`, `deposit_trn.is_opening_entry`, `loan_oe`,
`trntr_oe`, `disb_oe`, `td_oe`, `lien_oe`, `pf_oe`. The application always writes them **false and never reads
them**, so an opening row dated P is summed like any other row. Onboarding sets them **true**, which marks the rows
for audit.

*TSIS precedent.*

- *`frmPortFromExcelSheet` and `frmLoanDisbursementOe` loaded a loan as three rows: an `I` row (disbursement), then a
  `D` row and an `R` row carrying principal demanded, interest and penal receivable, and principal collected. §15.4
  uses the same pattern.*
- *TSIS also wrote one RD instalment twice (on the opening trn row and the balance row). This spec writes a single
  row.*

### 2.3 Gaps that onboarding has to fill

**Values no screen captures.** These are needed by the ECS screens, but no data-entry screen captures them today. Until now they came only
from the TSIS migration:

| Value | Used by |
|---|---|
| `mem_master.office_id` (pay office) | demand and recovery, which group members by it |
| `basicpay` | deposit demands set as a percentage of basic pay |
| `dob`, `doj`, `dor`, `designation` | loan sanction, which works out the retirement date from `dob` |
| dividend and thrift-interest amounts | — |

**Ledgers with no column to map them.** Three tally ledgers have nowhere to be recorded:

- interest payable on thrift and family welfare deposits;
- interest receivable on loans;
- interest payable on FD / RD. Spec 36 proposes `termdeposit_schemes.intpayableled_id`.

**A column too small for its ids.**
- `deposit_trn.pble_master_id` is `integer`, but `mem_payable_master.pblemaster_id` holds 12-digit branch-scoped ids
  (`110050000051`).
- So an interest-payable row cannot be linked to its year until the column is widened (§17).

**Upload and download patterns to reuse.**

| Need | Code |
|---|---|
| Read uploads | `BusinessLogic/Concrete/EcsRecoverySheetReader.cs` (ExcelDataReader; header found by name; `Row N:` messages) |
| Write xlsx with no package | `Utility/ReportWorkbook.cs`, `Utility/SingleSheetWorkbook.cs` |
| Send a file to the browser | `saveAsFile` in `UI.Client/wwwroot/js/render_rdlc.js` |

**Id allocation.** Use `Utility/BranchScopedId.cs` (`Next`, `Floor`) with an in-memory allocator, the same way
`EcsDemandIdAllocator` does (`Repository/Concrete/EcsDemandRepository.cs:653`). Two things must be avoided:

- `MaxId.GetMaxIdWithBrCode` always returns 0;
- the shared add-methods collide when one transaction adds several rows to the same table.

## 3. The process end to end

### 3.1 Platform team, before the invite

1. **Agreement and e-mail.** Record the agreement and verify the admin's e-mail, as in specs 26 and 27.
2. **Create the society.**
   - `gen_bank_name`: `bank_type 3`; `brcode` = the 4-character Society Code (spec 22); **`is_onboarding_complete = false`**.
   - `fin_yr_master`: one row for the year of C (1 April to 31 March).
   - `business_day`: one row per day of that year. The **first open day (N) is C**. Days before a mid-year C must not be
     open (§19, P1).
   - `onb_session`: one row (§15.1) holding C and P.
3. **Send the invite.**
   - **Login id = the admin's e-mail address** (lower-cased).
   - A random temporary password, `must_change_password = true`, and the existing expiry.
   - The e-mail gives the application URL, the login id and the password, and says that a new password will be asked
     for and the onboarding wizard opens after it.

Changes to spec 27 that this needs are listed in §17, item 2.

### 3.2 Society admin, first login

1. Sign in with the e-mail address and temporary password. The existing gate sends the admin to `/change-password`.
2. Set a new password (the policy is unchanged: at least 12 characters, upper and lower case, a digit). The app sends the admin back to `/login`.
3. Sign in again. The onboarding gate (§4) now sends every request to **`/onboarding`**.

### 3.3 Wizard steps

| Step | Workbook | Needs | What the admin does |
|---|---|---|---|
| 1 | Setup (`ONB-1-Setup.xlsx`) | — | Download the template (pre-filled with the ECS default chart of accounts, schemes and settings), adapt it, upload, fix errors |
| 2 | Ledger openings (`ONB-2-Ledgers.xlsx`) | 1 valid | Opening trial balance as at P |
| 3 | Members (`ONB-3-Members.xlsx`) | 1 valid | KYC, share capital, dividend payable, suspense, deposits, interest payable |
| 4 | Member loans (`ONB-4-Loans.xlsx`) | 1, 3 valid | Member loans |
| 5 | Fixed and recurring deposits (`ONB-5-Deposits.xlsx`) | 1, 3 valid | FD, RD, joint holders, loans on FD/RD, liens |
| 6 | Employees (`ONB-6-Employees.xlsx`) | 1 valid | Staff, pay structure, PF, staff loans, staff suspense |
| 7 | Verify and tally | 1–6 uploaded | Run the tally (§13), read or download the discrepancy report (§14), acknowledge warnings |
| 8 | Declaration and commit | 7 clean | Name and designation of the certifying officer, a tick-box declaration, then **Complete onboarding** (§15.2) |

Each workbook can be re-uploaded as often as needed until commit.

- **Templates for steps 2–6.** They are generated only after Setup is valid, so their `Lists` sheet carries the
  society's own codes.
- **Re-uploading Setup.** The later steps are re-validated against the new setup automatically.
- **Nothing to report.** A society with nothing to report in a workbook (for example, no employees) uploads it with
  empty data sheets.

### 3.4 Statuses

| Level | Values |
|---|---|
| Step | `NOT_STARTED` → `UPLOADED` → `ERRORS` / `WARNINGS` / `OK` |
| Session (`onb_session.status`) | `INVITED` → `IN_PROGRESS` (first upload) → `VERIFIED` (step 7 clean) → `COMPLETE`. Only the platform team can set `REOPENED`, and only before any voucher exists (§16). |

Any upload after `VERIFIED` puts the session back to `IN_PROGRESS`.

## 4. Routing and UI gate

### 4.1 The flag

`gen_bank_name.is_onboarding_complete boolean not null default true`.

- **Default true.** Every live PCARDB bank and the existing ECS branches (11005, 1429) stay exactly as they are.
- **Who sets it.** Only the platform's create-society step (§3.1) sets it to false. Only the commit (§15.2) sets it
  back to true.
- **Not in the JWT.** The flag is not baked into the JWT; the reasons are the same as for `SocietyType` (CLAUDE.md,
  "Auth and session context").

### 4.2 Server gate

This is a middleware placed immediately after the existing must-change-password block in `Program.cs`, and built the
same way. On every authenticated request it reads the flag for the claims `BrCode`. It may cache the value per branch
for a few seconds. When the flag is **false**:

| Request | Result |
|---|---|
| `/onboarding` and below, `/api/onboarding/*` | allowed |
| `api/Auth/me`, `api/Auth/logout`, `api/Auth/change-password`, `/change-password`, `/login` | allowed |
| `/_framework`, `/_content`, `/_blazor`, `css`, `js`, `lib`, `favicon` | allowed. `/_blazor` is needed so that logout works; the must-change gate omits it today. |
| any other `/api/...` | **403**, body `"Onboarding is not complete for this society."` |
| any other page | redirect to `/onboarding` |

Within `/api/onboarding/*`:

- every write needs role **Admin** of that `BrCode`;
- the platform roles (`PlatformOnboarding`, `SuperAdmin`) get read-only status endpoints for any society.

The gate also blocks `api/BusinessDay/*`, so **Day Begin cannot run before onboarding is complete**.

### 4.3 Client and layout

- **The flag on the client.** `UserInfoDto.IsOnboardingComplete` is filled by `api/Auth/me`, which already runs on
  every auth-state read. `CookieAuthStateProvider` adds it as an `OnboardingComplete` claim, as it does for
  `SocietyType`.
- **Login.** `Login.razor` goes to `/change-password` if the password must change, otherwise to `/onboarding` if
  onboarding is incomplete, otherwise to `/`.
- **New layout.** `UI.Client/Components/Layout/OnboardingLayout.razor` is a minimal layout:
  - a header with the society name, the cut-over date, the user and **Logout**;
  - the step indicator;
  - the body;
  - **no `NavMenu`, no module hotspots, no dashboard**.
- **New page.** `Pages/Onboarding/Onboarding.razor` (`/onboarding`):
  - `@rendermode InteractiveWebAssembly`;
  - `@attribute [Authorize(Roles = "Admin")]`;
  - `@layout OnboardingLayout`;
  - one child component per step.
- **Belt and braces.** `MainLayout` also skips rendering `NavMenu` when the flag is false.

### 4.4 Completion

The commit sets the flag to true. The next request passes the gate.

- The wizard shows **Go to dashboard**, which navigates to `/`.
- `NavMenu` renders the DB-driven menu for the Admin role.
- No re-login is needed, because the flag is read live and not from the token.

### 4.5 As built (the gate only)

The gate is in code. The workbooks, tally and commit are not. Where the gate differs from §4.1–§4.3:

- **The flag is not mapped on `Gen_Bank_Name`.** `OnboardingRepository` reads it with raw SQL (`bool_and` over the
  branch's rows), so the code can deploy before `37-onboarding.sql`. A missing column, no row or a null all mean
  *complete*. After a missing-column error the read is skipped for five minutes. Nothing else is cached.
- **The allow-list** is all of `/api/Auth` (login, refresh, me, logout, change-password), plus any non-API path whose
  last segment has a file extension. It does not list `css`, `js`, `lib` and `favicon` one by one.
- **The page** is `Pages/Onboarding/OnboardingWizard.razor` with `[Authorize]`, not `[Authorize(Roles = "Admin")]`. A
  Maker or Checker of a gated society otherwise lands on "not authorised" with no way out. Instead they see the steps
  and a note that only the Admin can do them. The header had no cut-over date and every step was *Not started* until
  steps 1 and 2 were built (§15.5).
- **`api/onboarding/Status`** reads the claims' `BrCode` only. The platform roles' any-society status and the
  Admin-only writes come with the wizard.

## 5. Workbook conventions

### 5.1 Files and sheets

- Format: **`.xlsx` only**. CSV cannot carry several sheets, and `.xls` has no advantage here.
- Size: at most **10 MB** per file and **50,000 data rows** per sheet (§19, P11).
- Each template is generated by the server for the society, and contains:
  - **`Instructions`**: the column list, codes and rules for every sheet;
  - the data sheets, in the order of this spec;
  - **`Lists`**: the codes the society may use (Setup codes, ledger codes, fixed lists). Steps 2–6 take these from the
    society's validated Setup;
  - a hidden sheet **`_template`**: workbook name, template version, `BrCode`, P, and generation time.
- An upload whose `_template` names another workbook, another society or an older template version is refused.

### 5.2 Columns and values

- **Headers.**
  - Row 1 of each data sheet holds the headers; data starts at row 2.
  - Headers are matched **by name**, ignoring case, spaces and punctuation, so columns may be moved.
  - An unknown column is ignored with a warning.
  - A missing **M** column is an error.
- **M / C / O.** Every column is marked **M** (mandatory), **C** (conditional; the rule says when it is mandatory) or
  **O** (optional).
- **Rows to avoid.**
  - Blank rows are skipped.
  - Merged cells, formulas that return errors, and "Total" rows are errors. Leave totals out; the tally does the
    adding.

| Type | Format |
|---|---|
| Text | Trimmed; the stated maximum length applies |
| Date | An Excel date cell, or text `dd-mm-yyyy`. All dates must be on or before P unless the rule says otherwise. |
| Amount | A number, rupees with at most 2 decimals; no `₹`, commas or brackets. **Never negative**; direction comes from the column, the role or the sheet. |
| Whole rupees | As Amount but with no decimals (for columns that are `int` in the database) |
| Rate | Percent per annum to 2 decimals (`9.5`, not `0.095`), unless the column says per month |
| Integer | Whole number |
| Y/N | `Y` or `N` |
| List | One of the values listed for the column; the template's `Lists` sheet has them |
| Code | A code defined in Setup (scheme, deposit, office, ledger) |

### 5.3 Identifiers

The society's **existing numbers are kept**: Member No, Employee No, Loan No, FD/RD No, ledger code.

- Members and staff already carry these numbers on passbooks, pay slips and certificates.
- The new-number generators must carry on from the highest number loaded (§17, item 11).

| Identifier | Rule |
|---|---|
| Member No / Employee No | Unique across M1 and E1 together, because both are `mem_master.memberno` |
| Loan No | Unique across L1, T4 and E4 |
| Deposit No | Unique across T1 and T2 |
| Setup codes | Unique within their sheet; used only inside the workbooks |

### 5.4 Signs

**Ledger openings** are entered as Debit or Credit in B1 and stored in the ledger's natural direction (§7). **Every
sub-ledger figure** is a positive amount whose meaning comes from its column: outstanding, payable, receivable. A
ledger whose opening is on the opposite side to its nature is a warning in B1. It is an error if the ledger is a
control ledger in §13.

## 6. Workbook 1 — Setup (`ONB-1-Setup.xlsx`)

The template comes pre-filled with the **ECS default**: a standard set of groups and ledgers, the usual schemes and
deposit types, the collection priority, and the settings. The society edits names, codes, rates and ledgers, and adds
or removes rows.

**Rule columns.** These are the columns that change how interest and demand are calculated. They are not in the
workbook. They come from the ECS default and are shown read-only in the wizard. The platform team changes them on the
society's onboarding record (§17, item 7).

### S1 Ledger Groups → `fin_ledger_grp`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Group Code | Text ≤ 10 | M | Unique | workbook key only |
| Group Name | Text ≤ 100 | M | Unique | `grp_name` |
| Class | List: Assets, Liabilities, Income, Expenditure | M | | `fnl_id` 1 / 2 / 3 / 4 |
| Serial No | Integer | O | Order in the final accounts | `grp_slno` |

### S2 Ledgers → `fin_ledger`, `map_general`, `map_banks`, `map_suspenseaccounts`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Ledger Code | Text ≤ 20 | M | Unique; the society's own ledger number | `led_no` |
| Ledger Name | Text ≤ 100 | M | Unique | `led_name` |
| Group Code | Code (S1) | M | | `grp_id`; `led_type` = the group's class; `led_realnominal` = 1 for Assets/Liabilities, 2 for Income/Expenditure |
| Ledger Role | List (below) | O | At most one role per ledger | see below |
| Bank Account No | Text ≤ 30 | C | M when the role is BANK | `map_banks.accountno` |
| Interest on Balance | Y/N | C | Suspense roles only | `map_suspenseaccounts.intcalc_application` |
| Interest Ledger Code | Code (S2) | C | M when Interest on Balance = Y | `map_suspenseaccounts.intled_id` |

| Ledger Role | How many | Effect |
|---|---|---|
| CASH | exactly 1 | `map_general.cash_led_id` |
| BANK | 0 or more | `map_banks` row; cheque details are asked for on these ledgers |
| SHARE_CAPITAL | exactly 1 | `map_general.sharecapital_led_id` |
| DIVIDEND_PAYABLE | exactly 1 | `map_general.dividend_led_id` (§18, D12) |
| MEMBER_SUSPENSE_RECEIVABLE | 0 or more | `map_suspenseaccounts.sus_type 1`; `led_sundry_type 1` |
| MEMBER_SUSPENSE_PAYABLE | 0 or more | `sus_type 2`; `led_sundry_type 2` |
| STAFF_SUSPENSE_RECEIVABLE | 0 or more | `sus_type 5`; `led_sundry_type 1` |
| STAFF_SUSPENSE_PAYABLE | 0 or more | `sus_type 6`; `led_sundry_type 2` |

Ledgers for schemes, deposits and payroll are **not** roles. They are named on S4, S5, S7 and S11, and §13 uses
those names.

A ledger may serve as a control ledger for **one** kind of sub-ledger only. A ledger named for two kinds (say, as a
loan principal ledger and as a suspense ledger) is an error.

### S3 Pay Offices → `refer_data` (`refertype 3`)

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Office Code | Text ≤ 10 | M | Unique | workbook key only |
| Office Name | Text ≤ 100 | M | Unique | `refername` |
| Recovery Through Office | Y/N | M | Y = salary recovery is sent to this office | `referfactoryrecovery` |
| Notes | Text | O | | `refernotes` |

### S4 Member Deposit Types → `deposit_masters`, `deposit_roi_templates`, `map_general`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Deposit Code | Text ≤ 10 | M | Unique | workbook key only (`deposit_id` allocated) |
| Deposit Name | Text ≤ 60 | M | | `deposit_name` |
| Kind | List: THRIFT, FAMILY_WELFARE, OTHER | M | Exactly one THRIFT; at most one FAMILY_WELFARE. Surety Relief Fund and similar are OTHER. | `map_general.thriftdeposit_dmid` / `familywelfaredepsitdm_id` |
| Deposit Ledger | Code (S2, Liabilities) | M | | `led_id` |
| Interest Ledger | Code (S2, Expenditure) | C | M when Interest Rate > 0 | `interest_led_id` |
| Interest Payable Ledger | Code (S2, Liabilities) | O | Blank = interest payable is not in the books (§13.3) | new `deposit_masters.interest_payable_led_id` (§17, item 9) |
| Penal Ledger | Code (S2, Income) | O | | `pi_led_id` |
| Demand Basis | List: FIXED, PERCENT_OF_BASIC | M | | |
| Fixed Amount | Amount | C | M for FIXED | `fixed_amount` |
| Percent of Basic | Rate | C | M for PERCENT_OF_BASIC | `percentage` |
| Maximum Amount | Amount | O | | `maximum_amount` |
| Frequency | List: MONTHLY, ANNUAL | M | | `frequency` M / A |
| Demand Month | Integer 1–12 | C | M for ANNUAL | `demand_month` |
| Member Chooses Amount | Y/N | M | Y = each member has their own monthly amount (M5) | `is_option_allowed` |
| Demand Arrears | Y/N | M | | `is_arrear_demand_applicable` |
| Portion to Other Ledger % | Rate | O | Pre-filled from the ECS default (the TSIS family welfare split) | `percentage_towards_other_ledger`, `percentage_towards_deposit` |
| Other Ledger | Code (S2) | C | M when the portion > 0 | `other_led_id` |
| Interest Rate | Rate | M | 0 allowed | `deposit_roi_templates.interest_rate` |
| Penal Rate | Rate | O | | `penal_interest_rate` |
| Rate With Effect From | Date | M | | `wef` |
| Interest Period (months) | Integer | O | Default 12 | `interest_calculation_period` |

### S5 Loan Schemes → `loan_schemes`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Scheme Code | Text ≤ 10 | M | Unique | workbook key only (`scheme_id` allocated) |
| Scheme Name | Text ≤ 60 | M | | `scheme_name` |
| Category | List: MEMBER_LOAN, FD_LOAN, RD_LOAN, STAFF_LOAN | M | At most one RD_LOAN. More than one FD_LOAN is a warning, because acc 13 picks the first. | `loan_type` 1 / 3 / 4 / 5; `is_member`, `is_staff` |
| Principal Ledger | Code (S2, Assets) | M | Several schemes may share one ledger | `prlled_id` |
| Interest Ledger | Code (S2, Income) | M | | `intled_id` |
| Penal Ledger | Code (S2, Income) | O | Default = Interest Ledger | `piled_id` |
| Interest Receivable Ledger | Code (S2, Assets) | O | Blank = interest receivable is not in the books (§13.3) | new `loan_schemes.intrecled_id` (§17, item 9) |
| Interest Receivable Reserve Ledger | Code (S2, Liabilities) | C | M when Interest Receivable Ledger is given (the contra / overdue interest reserve) | new `loan_schemes.intrecresled_id` |
| Repayment | List: EQUAL_PRINCIPAL, EMI, BULLET | M | FD_LOAN and RD_LOAN are always BULLET | `inst_type` 1 / 2 / 3; 4 for FD/RD loans |
| Maximum Loan Amount | Amount | O | | `maximumloanamount` |
| Maximum Period (months) | Integer | O | | `maximumprincipalperiod` |
| Loan No Prefix | Text ≤ 6 | O | | `loannostartwith` |
| Surety Required | Y/N | O | | `issuritymemberrequired` |

Rule columns from the ECS default, which only the platform team can change: `disb_type`, `dem_frequency`, `int_frequency`, `int_application`,
`pi_application`, `iod_application`, `adv_prl_application`, `staffloan_int_type`, `isstaffadvance`,
`adoptloaneligibility`, `adoptloanlimit`, `matchsharecapital`, `deductpreviousloans`, `isdeductbalances`,
`intfromtemplate`.

### S6 Loan Interest Rates → `loan_roi_template`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Scheme Code | Code (S5) | M | | `scheme_id` |
| With Effect From | Date | M | At least one row per scheme dated ≤ C | `wef` |
| Rate | Rate | M | For RD_LOAN: the **margin** over the highest RD rate (spec 17) | `roi`; `agency 'S'` |
| Penal Rate | Rate | O | | `pi` |

### S7 FD / RD Schemes → `termdeposit_schemes`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Scheme Code | Text ≤ 10 | M | Unique | workbook key only (`tdscheme_id` allocated) |
| Scheme Name | Text ≤ 60 | M | | `tdscheme_name` |
| Type | List: FD, CASH_CERTIFICATE, RD, SECURITY_DEPOSIT | M | At most one SECURITY_DEPOSIT (acc 42 picks the branch's single `S` scheme) | `tdschemetype` F / C / R / S |
| Minimum Period | Integer | M | | `minimumperiod` |
| Maximum Period | Integer | M | ≥ minimum | `maximumperiod` |
| Period Unit | List: DAYS, MONTHS, YEARS | M | | `periodtype` D / M / Y |
| Deposit Ledger | Code (S2, Liabilities) | M | | `led_id` |
| Interest Ledger | Code (S2, Expenditure) | M | | `intled_id` |
| Interest Payable Ledger | Code (S2, Liabilities) | O | Blank = not in the books (§13.3) | `intpayableled_id` (proposed by spec 36) |
| Penal Ledger | Code (S2, Income) | C | M for RD | `piled_id` |

### S8 FD / RD Interest Rates → `termdeposit_roi_template`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Scheme Code | Code (S7) | M | | `tdscheme_id` |
| With Effect From | Date | M | | `wef` |
| Period From | Integer | M | | `periodbegin` |
| Period To | Integer | M | ≥ Period From. Bands of one scheme and one date must not overlap. | `periodend` |
| Period Unit | List: DAYS, MONTHS, YEARS | M | | `periodtype` |
| Rate | Rate | M | | `roi` |
| RD Penal Rate (% per month) | Rate | C | M for RD schemes | `penalrateforrd` |

### S9 Deposit Rules → `termdeposit_fctemplate`, `termdeposit_loaneligibletemplate`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Rule | List: FD_PREMATURE_REDUCTION, RD_PREMATURE_REDUCTION, FD_LOAN_ELIGIBILITY, RD_LOAN_ELIGIBILITY | M | | `fctemplate.td_type` 3 / 4; `loaneligibletemplate.td_type` 1 / 2 |
| With Effect From | Date | M | | `tdfc_wef` / `wef_date` |
| Percent | Rate | M | Reduction in rate for premature closure, or the % of the deposit that may be lent | `tdfc_roi` / `elig_per` |

### S10 Society Settings → `map_general`, `mem_collection_priority`

**S10a Settings** is a two-column sheet (Setting, Value), pre-filled:

| Setting | Value | Loads into |
|---|---|---|
| Member Identified By | MEMBER_NO or PERSONAL_NO | `map_general.ismemno` |
| Retirement Age (years) | Integer | `tsisretirementageinmonths` (× 12) |
| Maximum Loan Limit | Amount | `maxloanlimit` |
| Minimum Instalments Before a Fresh Loan | Integer | `mininstalmentsforloan` |
| Share Capital % of Loan Outstanding | Rate | `sharecapitalpercentageonloanos` |
| Demand Restricted Amount | Amount | `demandrestrictedamount` |
| FD Interest on Monthly Basis | Y/N | `isfdintcalconmonthbasis` |
| Share Face Value | Amount | today the constant `ShareFaceValue = 10` (§17, item 12) |
| Excess Recovery Ledger | Code (S2, role MEMBER_SUSPENSE_PAYABLE) | the `DBY` row of `mem_collection_priority` (spec 13) |
| Last Salary Month Paid | `mmm-yyyy` | the first payroll run is for the following month |

**S10b Collection Priority** is the order in which recovery is appropriated (spec 13). It is pre-filled with the ECS
default, and the society may reorder it.

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Priority No | Integer | M | Unique, 1..n | `priorityno` |
| Head | List: DPI, D, LPI, LI, LP, RD, DTO, DBY, LPA | M | | `prioritytype` |
| Scheme or Deposit Code | Code (S4 / S5) | C | M for loan and deposit heads | `scheme_id` / `deposit_id` |

### S11 Payroll Setup → `pay_components`, `pay_template`, `pay_gen_info`

**S11a Pay Components**

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Component Code | Text ≤ 10 | M | Unique. BP, DA, HRA, CCA, MA, PF, VPF and SOC are reserved for their usual meanings. | `component_code` |
| Component Name | Text ≤ 60 | M | | `component_name` |
| Type | List: EARNING, DEDUCTION | M | | `component_type` 1 / 2 |
| Ledger Code | Code (S2) | M | | `led_id` |
| Method | List: FIXED, PERCENTAGE | M | | `calculation_method` |
| Basis | Component Code | C | M for PERCENTAGE (for example DA on BP) | `calculation_basis` |
| Maximum | Amount | O | | `maximum_amount` |
| DA Applicable | Y/N | O | | `is_da_applicable` |
| Display Order | Integer | O | | `display_order` |

**S11b Pay and PF Settings** is a Setting/Value sheet:

| Setting | Loads into |
|---|---|
| With Effect From | `pay_template.wef` |
| DA % | `da_percent` |
| PF % | `pf_percent` |
| PF Interest Rate | `pf_roi` |
| Salary Ledger | `salary_led_id` |
| Employee PF Ledger | `emp_pf_led_id` |
| VPF Ledger (blank = Employee PF Ledger) | tally only (R11) |
| Society PF Ledger | `banks_pf_led_id` |
| Interest on PF Ledger | `int_on_pf_led_id` |
| Ex-gratia Ledger | `exgratia_led_id` |
| Bonus Ledger | `bonus_led_id` |
| PF Fund Kept by the Society | Y/N. N = PF goes to EPFO, E3 must be empty, and R11 and R12 are skipped. |

**S11c Designations, Categories, Grades** (Type, Name) → `pay_gen_info`. `emp_master` rows are listed through an
inner join on these, so every designation used in E1 must be here.

## 7. Workbook 2 — Ledger openings (`ONB-2-Ledgers.xlsx`)

### B1 Opening Trial Balance → `fin_ledger_trn`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Ledger Code | Code (S2) | M | **Every** S2 ledger exactly once (a zero balance is allowed) | `led_id` |
| Ledger Name | Text | O | If given, must match S2 (this catches rows shifted by a sort) | — |
| Debit | Amount | C | Only one of Debit and Credit may be non-zero | |
| Credit | Amount | C | | |

**What is written.**
- One `fin_ledger_trn` row per ledger for the year of C:
  - `ob_amt` = Dr − Cr for Assets and Expenditure, and Cr − Dr for Liabilities and Income;
  - `tot_rpt_amt` = `tot_pmt_amt` = 0;
  - `cb_amt` = `ob_amt`.
- No row is written for any other year.

**Checks.**
- Σ Debit = Σ Credit, to the paisa (R14).
- Cut-over on 1 April: every Income and Expenditure ledger must be nil (error).
- Mid-year cut-over: they carry the year-to-date figures.
- A cash balance below zero is an error.
- A bank ledger with a credit balance is a warning (overdraft).

## 8. Workbook 3 — Members (`ONB-3-Members.xlsx`)

Members who are **closed or expired but still have dues** (share refund, dividend, deposits, suspense) are included,
with their status. Otherwise those dues cannot be settled. Society employees go in E1, not here.

### M1 Member KYC → `mem_master`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Member No | Text ≤ 20 | M | Unique (§5.3) | `memberno`, `existing_memberno` |
| Personal No | Text ≤ 20 | C | M when S10a Member Identified By = PERSONAL_NO; unique | `perno` |
| Token No | Text ≤ 20 | O | | `tickettokengangno` |
| Member Class | List: A_CLASS, ASSOCIATE, NOMINAL | M | | `membertype` 1 / 2 / 3 |
| Admission Date | Date | M | | `admissiondate` |
| Resolution No | Text | O | | `resolutionno` |
| Resolution Date | Date | O | | `resolutiondate` |
| Title | List: MR, MRS, MISS, DR | M | | `salutation` |
| Member Name | Text ≤ 100 | M | | `membername` |
| Relation | List: SON_OF, DAUGHTER_OF, WIFE_OF, HUSBAND_OF | M | | `relation_type` |
| Father / Spouse Name | Text ≤ 100 | M | | `fathername` |
| Gender | List: MALE, FEMALE, OTHER | M | | `gender` 1 / 2 / 3 |
| Date of Birth | Date | M | Age 18 or over at admission (warning) | `dob`; `age` derived |
| Religion | List | O | Blank = "Not stated" (§19, P13) | `religion_id` |
| Community | List | O | Same | `comm_id` |
| Mobile No | Text, 10 digits | M | | `mobileno` |
| Alternate Mobile | Text, 10 digits | O | | `alternative_mobileno` |
| E-mail | Text | O | Valid format | `emailid` |
| Present Address 1 / 2 / 3 | Text ≤ 100 | M (line 1) | | `preadd1`–`3` |
| Present PIN | Text, 6 digits | M | | `prepin` |
| Permanent Address 1 / 2 / 3, PIN | Text | O | Blank = same as present | `peradd1`–`3`, `perpin` |
| PAN | Text | O | Format `AAAAA9999A`; unique (warning if repeated) | `panno` |
| Aadhaar | Text, 12 digits | O | Verhoeff check digit; unique (warning). Masked in every output (§14). | `aadharno` |
| Nominee Name | Text | M | | `nomineename` |
| Nominee Age | Integer | O | | `nomineeage` |
| Nominee Relationship | Text | M | | `nomineerelationship` |
| Pay Office Code | Code (S3) | C | M for ACTIVE members | `office_id` |
| Designation | Text | O | | `designation` |
| Section | Text | O | | `section_name` |
| Date of Joining Service | Date | O | | `doj` |
| Date of Retirement | Date | O | Blank = Date of Birth + S10a retirement age | `dor` |
| Permanent Employee | Y/N | O | | `ispermanent` |
| Basic Pay | Amount | C | M for ACTIVE members when any S4 deposit is PERCENT_OF_BASIC | `basicpay` |
| Gross Pay | Whole rupees | O | | `grosspay` |
| Surety Member No | Member No | O | The member's standing surety | `suretymem_id` |
| SB Account No / Bank Name / IFSC | Text | O | IFSC format `AAAA0XXXXXX` | `sbaccountno`, `bankname`, `ifsccode` |
| Status | List: ACTIVE, INACTIVE, CLOSED, EXPIRED | M | INACTIVE members are left out of the demand | `memberstatus` 1 / 2; `isaccountclosed`; `ismemexpired` |
| Status Date | Date | C | M for CLOSED and EXPIRED | `accountcloseddate` / `expireddate` |
| Status Reason | Text | O | | `inactivestatus` |

Written on every row: `member_oe = true`, `isexistingmember = true`, `memberdelete = false`, `brcode`, `usr_id`,
`yr_id`.

### M2 Share Capital → `mem_trn` (`trn_type 3`)

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Member No | Member No | M | One row per member | `mem_id` |
| Share Amount | Amount | M | > 0. A multiple of the face value (warning otherwise). A CLOSED member with shares is a warning. | `rpt_amt` |
| No. of Shares | Integer | O | Must equal Share Amount ÷ face value | check only |
| Share Certificate No | Text | O | | not stored (no column; §20, item 19) |

Each row is dated P on the SHARE_CAPITAL ledger, with `memtrn_oe = true`.

### M3 Dividend Payable → `mem_payable_master`, `mem_trn`

**M3a Dividend Years**, one row per year that still has unpaid dividend:

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Year | Text, `yyyy-yy` | M | Unique | |
| From Date / To Date | Date | M | | `fromdate`, `todate` |
| Dividend Rate | Rate | M | | `roi_pble` |

Each year becomes a `mem_payable_master` row with `pbletype 1`, `master_status 'T'` and `led_id` = the SHARE_CAPITAL
ledger.

**M3b Dividend Payable**, one row per member per year:

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Member No | Member No | M | | `mem_id` |
| Year | Year (M3a) | M | (Member, Year) unique | `pblemaster_id` |
| Unpaid Dividend | Amount | M | > 0 | `intcalc_amt` |

Each row is a `mem_trn` row with `trn_type 3`, the SHARE_CAPITAL ledger, `rpt_amt = 0`, `intcalc_date` = the year's To
Date and `trn_date` = P. It leaves the share balance untouched.

### M4 Member Suspense → `mem_trn` (`trn_type 1 / 2`)

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Member No | Member No | M | | `mem_id` |
| Ledger Code | Code (S2, MEMBER_SUSPENSE_RECEIVABLE or _PAYABLE) | M | (Member, Ledger) unique | `led_id`; the role gives `trn_type` 1 or 2 |
| Amount | Amount | M | > 0 | receivable → `pmt_amt`; payable → `rpt_amt` |
| Interest Payable | Amount | O | Only for ledgers with Interest on Balance = Y | `intcalc_amt` |
| Particulars | Text | O | | not stored |

### M5 Member Deposits → `deposit_trn`, `deposit_options`

One row per member per deposit type. Thrift, family welfare and every OTHER type (for example Surety Relief Fund) use
this one sheet.

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Member No | Member No | M | | `mem_id` |
| Deposit Code | Code (S4) | M | (Member, Deposit) unique | `deposit_id` |
| Balance | Amount | M | ≥ 0 | `receipt_amount` |
| Monthly Amount | Amount | C | M when the type has Member Chooses Amount = Y | `deposit_options.option_amount` |
| Monthly Amount From | Date | C | M with Monthly Amount; ≤ C | `deposit_options.wef` |
| Arrears | Amount | O | Demanded and not received as at P | `demand_amount` = Balance + Arrears |
| Penal Pending | Amount | O | | `penal_interest_calculated_amount` |
| Penal Calculated Up To | Date | C | M when Penal Pending > 0 | `penal_interest_calculated_date` |

Each row is one `deposit_trn` row with `status ''`, `trn_date` = `due_date` = P, `is_opening_entry = true`,
`is_active = true`, `trn_slno 1` and `pble_master_id 0`.

### M6 Deposit Interest Payable → `mem_payable_master`, `deposit_trn`

**M6a Interest Years** (Deposit Code, Year, From Date, To Date, Rate), one row per deposit type and year that still
has unpaid interest. Each row becomes a `mem_payable_master` row:

- `pbletype` 2 for THRIFT and 3 for FAMILY_WELFARE;
- for OTHER there is no type yet (§19, P5);
- `master_status 'T'`;
- `led_id` = the deposit ledger.

**M6b Interest Payable**, one row per member per deposit type per year:

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Member No | Member No | M | | `mem_id` |
| Deposit Code | Code (S4) | M | | `deposit_id` |
| Year | Year (M6a, same deposit) | M | (Member, Deposit, Year) unique | `pble_master_id` (needs §17, item 9) |
| Interest Payable | Amount | M | > 0 | `interest_calculated_amount` |

Each row is a `deposit_trn` row with `receipt_amount 0`, `interest_calculated_date` = the year's To Date and
`trn_date` = P.

## 9. Workbook 4 — Member loans (`ONB-4-Loans.xlsx`)

### L1 Member Loans → `loan_master`, `loan_disb`, `loan_roi`, `loan_inst`, `loan_members`, `loan_trn`

Only **live** loans go here: principal outstanding > 0, or anything still receivable. Loans closed before P stay in
the old system.

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Loan No | Text ≤ 20 | M | Unique (§5.3) | `loan_no` |
| Member No | Member No | M | A CLOSED member is an error; an EXPIRED member is a warning | `mem_id` |
| Scheme Code | Code (S5, MEMBER_LOAN) | M | | `scheme_id`; `loan_type 1` |
| Sanction No | Text | O | | `res_no` |
| Sanction Date | Date | M | ≤ Disbursement Date | `res_date`, `san_date` |
| Disbursed Amount | Amount | M | > 0 | `san_amt` (§18, D15); `loan_disb.socdisb_amt`; `I` row `disb_amt` |
| Disbursement Date | Date | M | | `loan_disb.disb_date`, `I` row |
| Rate | Rate | M | | `loan_master.roi`; `loan_roi.roi` (`agency 'S'`) |
| Penal Rate | Rate | O | | `pi` |
| Rate Effective From | Date | O | Default = Disbursement Date; ≤ P | `loan_roi.roi_wef` |
| No. of Instalments | Integer | M | | `prl_prd` |
| Instalment Amount | Amount | M | | `inst_amt`; `loan_inst.inst_amt` |
| First Due Date | Date | M | After Disbursement Date | `firstprl_duedate`, `firstint_duedate` |
| Principal Outstanding | Amount | M | ≤ Disbursed Amount | `R` row (§15.4) |
| Principal Overdue | Amount | O | Demanded and not paid; ≤ Outstanding | `D` row (§15.4) |
| Principal Paid in Advance | Amount | O | Not together with Overdue | `D` row (§15.4) |
| Interest Receivable | Amount | M | 0 allowed | `D` row `intcalc_amt` |
| Interest Calculated Up To | Date | M | Disbursement Date ≤ date ≤ P. Interest after this date is charged by the application. | `D` row `intcalc_date` |
| Penal Receivable | Amount | O | Only for schemes whose penal rule applies (`pi_application` 2 or 3) | `D` row `picalc_amt` |
| Penal Calculated Up To | Date | C | M when Penal Receivable > 0 | `D` row `picalc_date` |
| Surety 1 Member No | Member No | C | M when the scheme has Surety Required = Y; not the borrower | `loan_members` (`mem_guarantor`) (§19, P4) |
| Surety 2 Member No | Member No | O | | `loan_members` |
| Instalments Recovered | Integer | O | Check only: a warning if it does not agree with the outstanding | — |

## 10. Workbook 5 — Fixed and recurring deposits (`ONB-5-Deposits.xlsx`)

### T1 Fixed Deposits → `termdeposit_master`, `termdeposit_members`, `termdeposit_trn`

This sheet takes schemes of type FD, CASH_CERTIFICATE and SECURITY_DEPOSIT. The staff security deposit goes here,
against an Employee No.

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Deposit No | Text ≤ 20 | M | Unique (§5.3) | `td_no` |
| Scheme Code | Code (S7: FD, CASH_CERTIFICATE, SECURITY_DEPOSIT) | M | | `tdscheme_id` |
| Holder No | Member No or Employee No | M | Employee No only for SECURITY_DEPOSIT | `mem_id`; `termdeposit_members` row 1 |
| Name on Deposit | Text | O | Default = the holder's name | `tdh_name` |
| Holder Age | Integer | O | | `tdh_age` |
| Mode of Operation | List (1–12) | O | Default SELF | `modeofoperation` |
| Open Date | Date | M | | `accountopendate` |
| Value Date | Date | M | ≥ Open Date | `valuedate` |
| Deposit Amount | Amount | M | > 0 | `depositamount`; opening trn `depositreceiptamount` |
| Period (months) / Period (days) | Integer | C | At least one > 0, within the scheme's limits (warning) | `periodinmonths`, `periodindays` |
| Rate | Rate | M | | `rateofinterest` |
| Maturity Date | Date | M | May be after P. A date ≤ P means matured but unpaid (warning). | `maturitydate` |
| Maturity Amount | Amount | M | | `maturityamount` |
| Interest Payout | List: ON_MATURITY, MONTHLY, QUARTERLY, HALF_YEARLY, ANNUAL | M | | `interestpayablefrequency` 0 / 1 / 3 / 6 / 12 |
| Compounding | List: NONE, QUARTERLY, HALF_YEARLY, ANNUAL | O | | `iscompoundinterest`, `compoundfrequency` |
| Discounted | Y/N | O | | `isdiscountrate` |
| Interest Payable | Amount | M | Incurred and not paid as at P; 0 allowed | interest trn `interestcalculatedamount` |
| Interest Calculated Up To | Date | C | M when Interest Payable > 0, or when the payout is periodic. For a periodic payout it should be a payout due date (warning otherwise; spec 36 §15.7). | interest trn `interestapplieddate` |
| Nominee 1 Name / Age / Relationship | Text / Integer / Text | O | | `nominee1*`; `isnomineeprovided` |
| Nominee 2 Name / Age / Relationship | | O | | `nominee2*` |

What is written:

- **Master.** `status 'N'`, `td_oe = true`, `accountclosed = false`; `lienmarked` comes from T5.
- **Opening trn row.** Dated the Value Date, with `depositreceiptamount` and `maturityamount`.
- **Interest trn row.** Written only when Interest Calculated Up To is given. It is dated P, with
  `interestcalculatedamount` and `interestapplieddate`.
- **Why the interest row matters.** Without it a periodic FD would be paid every period since its value date at its
  first Day End, because Day End catches up from max(`interestapplieddate`), else the value date.

### T2 Recurring Deposits → `termdeposit_master`, `termdeposit_members`, `termdeposit_trn`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Deposit No | Text ≤ 20 | M | Unique (§5.3) | `td_no` |
| Scheme Code | Code (S7: RD) | M | | `tdscheme_id` |
| Holder No | Member No | M | | `mem_id`; `termdeposit_members` row 1 |
| Open Date | Date | M | | `accountopendate` |
| Value Date | Date | M | The first instalment's date | `valuedate` |
| Instalment Amount | Whole rupees | M | `termdeposit_trn.instalmentamount` is `int` | `depositamount`, `instalmentamount` |
| Period (months) | Integer | M | Not a multiple of 12 is a warning (spec 15 opens only multiples of 12) | `periodinmonths` |
| Rate | Rate | M | | `rateofinterest` |
| Penal Rate (% per month) | Rate | O | Default from S8 | `penalrate` |
| Maturity Date / Maturity Amount | Date / Amount | M | | `maturitydate`, `maturityamount` |
| Instalments Paid | Integer | M | 0 to Period | `noofinstalments` |
| Amount Received | Amount | M | A warning if it is not Instalments Paid × Instalment Amount | `depositreceiptamount` |
| Last Instalment Date | Date | O | | `lastinstalmentdate` |
| Penal Pending | Amount | O | | `penalcalculatedamount` |
| Penal Calculated Up To | Date | C | M when Penal Pending > 0 | `penalapplieddate` |
| Interest Payable | Amount | O | Only if the society provides for RD interest | `interestcalculatedamount` |
| Interest Calculated Up To | Date | C | M when Interest Payable > 0 | `interestapplieddate` |
| Recover Through Salary | Y/N | M | Y = included in the monthly demand | `status` D / N |
| Nominee 1 / 2 | | O | | `nominee*` |

What is written:

- **Master.** `interestpayablefrequency 0`, `td_oe = true`.
- **One trn row, dated P.** It carries `depositdemandamount` = `depositreceiptamount` = Amount Received, the instalment
  count, the last instalment date, penal and interest. There is no separate first-instalment row, so the TSIS double
  count (§2.2) cannot happen.

### T3 Joint Holders → `termdeposit_members`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Deposit No | Deposit No (T1 / T2) | M | | `td_id` |
| Holder Sl No | Integer | M | 2..n; unique per deposit | `mem_slno` |
| Member No | Member No | M | Not the first holder | `mem_id` |

### T4 Loans on Deposits → `loan_master`, `loan_disb`, `loan_roi`, `loan_trn`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Loan No | Text ≤ 20 | M | Unique (§5.3) | `loan_no` |
| Scheme Code | Code (S5: FD_LOAN or RD_LOAN) | M | | `scheme_id`; `loan_type` 3 / 4 |
| Member No | Member No | M | | `mem_id` |
| Loan Date | Date | M | | `san_date`, `disb_date`, `I` row |
| Loan Amount | Amount | M | > 0 | `san_amt`, `disb_amt` |
| Rate / Penal Rate | Rate | M / O | | `roi`, `pi`; `loan_roi` |
| Due Date | Date | M | For an RD loan, the latest maturity of its RDs | `last_duedate` |
| Principal Outstanding | Amount | M | ≤ Loan Amount | `R` row |
| Interest Receivable | Amount | M | 0 allowed | `D` row `intcalc_amt` |
| Interest Calculated Up To | Date | M | Loan Date ≤ date ≤ P | `D` row `intcalc_date` |
| Penal Receivable / Calculated Up To | Amount / Date | O / C | | `D` row `picalc_*` |

`prl_prd` and `inst_amt` are set to 0. `securityfacevalue` and `drawingpower` are taken from T5.

### T5 Liens → `lien`, `lien_trn`, `termdeposit_master.lienmarked`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Loan No | Loan No (T4) | M | Every T4 loan needs at least one row | `loan_id` |
| Deposit No | Deposit No (T1 / T2) | M | A deposit may back **one** open loan only. The holder should be the borrower or a joint holder (warning otherwise). | `td_id` |
| Amount Secured | Amount | O | Default = pro-rata to deposit value, with the last deposit taking the remainder (spec 17) | `lientr_amount` |

What is written:

- **`lien`.** One row per loan:
  - `td_id` = the first deposit;
  - `td_amount` = Σ deposit value;
  - `lien_amount` = the loan amount;
  - `lien_recovered` = loan − outstanding.
- **`lien_trn`.** One row per deposit.
- **The deposit.** `lienmarked = true`.

Loan outstanding above the S9 eligibility % of the deposits is a warning.

## 11. Workbook 6 — Employees (`ONB-6-Employees.xlsx`)

### E1 Employee Master → `mem_master` (`membertype 4`), `emp_master`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Employee No | Text ≤ 20 | M | Unique across M1 and E1 (§5.3) | `memberno`, `perno` |
| Name, Father / Spouse Name, Gender, Date of Birth | as M1 | M | | `membername`, `fathername`, `gender`, `dob` |
| Mobile, Address 1–3, PIN | as M1 | M (mobile, line 1, PIN) | | `mobileno`, `preadd*`, `prepin` |
| PAN, Aadhaar | as M1 | O | | `panno`, `aadharno` |
| SB Account No, IFSC | Text | O | Salary account | `sbaccountno`, `ifsccode` |
| Nominee Name / Age / Relationship | as M1 | M (name, relationship) | | `nominee*` |
| Date of Joining | Date | M | | `doj` |
| Date of Retirement | Date | O | | `dor` |
| Designation | Name (S11c) | M | | `emp_desgn`, `emp_desgn_id` |
| Category / Grade | Name (S11c) | O | | `emp_category_id`, `emp_grade_id` |
| Scale of Pay | Text | O | | `emp_scale` |
| Basic Pay | Amount | M | Must equal the BP line in E2 | `emp_basic` |
| Personal Pay / Grade Pay | Amount | O | | `emp_perpay`, `emp_gradepay` |
| VPF Amount | Amount | O | | `emp_vpf` |
| Next Increment Date | Date | O | | `emp_increment_date` |
| Marital Status | List | O | | `emp_marital_status` |
| Status | List: WORKING, SEPARATED | M | A SEPARATED employee is listed only if PF, a loan or a suspense balance remains | SEPARATED → `memberdelete`, `accountcloseddate` |

### E2 Pay Structure → `pay_component_assignments`

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Employee No | Employee No | M | | `employee_id` |
| Component Code | Code (S11a) | M | (Employee, Component) unique; BP mandatory for WORKING employees | `component_id` |
| Amount | Amount | C | M for FIXED components | `assigned_value` |
| Percentage | Rate | C | M for PERCENTAGE components | `percentage` |
| Maximum | Amount | O | | `maximum_amount` |
| Effective From | Date | M | ≤ C | `effective_date` |

### E3 Provident Fund Balances → `emp_pf`

Fill this sheet only when the society keeps the PF fund itself (S11b). It stays empty when PF goes to EPFO.

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Employee No | Employee No | M | One row per employee | `mem_id` |
| Employee PF Balance | Amount | M | | `pf_subscription`, `pf_balance` |
| VPF Balance | Amount | O | | `vpf_contribution`, `vpf_balance` |
| Society Contribution Balance | Amount | O | | `bpf_contribution`, `bpf_balance` |
| Interest Credited Up To | Date | M | | `int_calc_upto`, `last_int_applicationdate` |
| Interest Accrued, Not Credited | Amount | O | | `pf_int_accrued` |

Each row is one `emp_pf` row: `pf_date` = P, `status 'OB'`, `pf_oe = true`, `voc_id` = the zero id.

### E4 Staff Loans

Staff loans use the same columns and tables as L1, with these differences:

- Employee No replaces Member No;
- the Scheme Code must be a STAFF_LOAN scheme (`loan_type 5`);
- there are no surety columns.

Recovery is through salary, as today (acc 39).

### E5 Staff Suspense → `mem_trn` (`trn_type 5 / 6`)

| Column | Type | M/C/O | Rule | Loads into |
|---|---|---|---|---|
| Employee No | Employee No | M | | `mem_id` |
| Ledger Code | Code (S2, STAFF_SUSPENSE_RECEIVABLE or _PAYABLE) | M | (Employee, Ledger) unique | `led_id`; `trn_type` 5 / 6 |
| Amount | Amount | M | > 0 | receivable → `pmt_amt`; payable → `rpt_amt` |
| Particulars | Text | O | | not stored |

## 12. Validation

### 12.1 Severity

| Severity | Meaning |
|---|---|
| **Error** | The figure cannot be loaded or would be loaded wrongly. It blocks Verify and Commit. The society corrects the workbook and uploads it again. |
| **Warning** | Unusual but possible (for example, an FD matured and unpaid at P). It does not block. Before commit, the Admin must acknowledge each warning, individually or per sheet; the acknowledgement records the user and time. |

Errors are raised in three passes. A later pass runs only on rows that passed the earlier ones, so one mistake does
not cause a cascade of messages.

### 12.2 Pass 1 — file and row

- The workbook belongs to this society, this step and the current template version (§5.1).
- Every required sheet and **M** column is present.
- **Values:**
  - each value parses as its type;
  - lengths are within limits;
  - List values are known;
  - amounts have no more than 2 decimals (whole rupees where stated);
  - no amount is negative;
  - dates are on or before P unless the rule allows otherwise.
- **C** columns are present when their condition holds.
- **Formats:** mobile, PIN, PAN, Aadhaar (Verhoeff check), IFSC, e-mail.
- No duplicate keys within the sheet.

### 12.3 Pass 2 — cross-sheet and business rules

- **References.**
  - Every code (scheme, deposit, office, ledger, year) exists in Setup.
  - Every Member No, Employee No, Loan No and Deposit No used on another sheet exists on its own sheet.
  - Uniqueness holds across sheets (§5.3).
- **Ledger use.**
  - Each ledger named in Setup has the class its column requires (for example, a deposit ledger must be a Liability).
  - No ledger is a control ledger for two kinds of sub-ledger.
- **Every rule in the sheet tables (§6–§11)**, for example:
  - outstanding ≤ disbursed;
  - overdue ≤ outstanding;
  - Interest Calculated Up To falls between the disbursement date and P;
  - an RD's instalments paid ≤ its period;
  - a deposit backs at most one loan.
- **Status consistency.** Each of these is a warning:
  - a CLOSED member with share capital;
  - an EXPIRED member with a live loan;
  - an INACTIVE member with a monthly deposit option;
  - a SEPARATED employee with nothing outstanding.
- **Duplicate PAN or Aadhaar** across members is a warning (§19, P13).

### 12.4 Pass 3 — tally

This pass is §13.

## 13. Tally against ledger openings

### 13.1 Rule

For each control ledger, the opening in B1 (as `ob_amt`, in its natural direction) must equal the total of the
sub-ledger figures that belong to it.

- Totals are grouped **by ledger, not by scheme**. Several schemes may share one ledger: at branch 11005 both FD loan
  schemes post to one principal ledger.
- Comparison is to the paisa: both sides are rounded to 2 decimals, and the difference must be **0.00**.
- There is **no tolerance and no override** (§18, D8).

### 13.2 Control ledgers

| # | Control ledger (from Setup) | Must equal | Sheets |
|---|---|---|---|
| R1 | SHARE_CAPITAL | Σ Share Amount | M2 |
| R2 | DIVIDEND_PAYABLE | Σ Unpaid Dividend | M3b |
| R3 | Each MEMBER_SUSPENSE_RECEIVABLE / _PAYABLE ledger | Σ Amount on that ledger | M4 |
| R4 | Each S4 Deposit Ledger | Σ Balance of the deposit types using it | M5 |
| R5 | Each S4 Interest Payable Ledger | Σ Interest Payable of those deposit types | M6b |
| R6 | Each S5 Principal Ledger | Σ Principal Outstanding of loans in schemes using it | L1, T4, E4 |
| R7 | Each S5 Interest Receivable Ledger | Σ Interest Receivable + Σ Penal Receivable of those loans | L1, T4, E4 |
| R8 | Each S5 Interest Receivable Reserve Ledger | The B1 opening of the receivable ledger(s) it is paired with | B1 |
| R9 | Each S7 Deposit Ledger | Σ Deposit Amount of FDs, cash certificates and security deposits + Σ Amount Received of RDs, for schemes using it | T1, T2 |
| R10 | Each S7 Interest Payable Ledger | Σ Interest Payable of those deposits | T1, T2 |
| R11 | Employee PF Ledger (and the VPF Ledger if separate) | Σ Employee PF Balance (+ Σ VPF Balance) | E3 |
| R12 | Society PF Ledger | Σ Society Contribution Balance | E3 |
| R13 | Each STAFF_SUSPENSE_RECEIVABLE / _PAYABLE ledger | Σ Amount on that ledger | E5 |
| R14 | Trial balance | Σ Debit = Σ Credit | B1 |

A control ledger whose B1 opening is not zero but which has no sub-ledger rows fails its rule. That is the case the
brief worries about: a ledger balance nobody can explain member by member.

### 13.3 Interest receivable and payable not carried in the books

Some societies keep interest receivable and interest payable only in their registers, not in their ledgers. For them:

- **The Setup column is left blank.** This covers the S4 or S7 Interest Payable Ledger and the S5 Interest Receivable
  Ledger.
- **The figures still load.** The sub-ledger figures are loaded, because recovery and payment need them.
- **They are not tallied.** The tally sheet lists them as "Not in books" with their total, and a warning must be
  acknowledged.

Interest receivable and its reserve are usually a year-end pair: Dr Interest Receivable, Cr Overdue Interest Reserve.
The application does not maintain that pair; interest collected is credited to the scheme's interest ledger. If the
pair is open at P, the society reverses it by journal after go-live, as it does every year (§19, P2).

## 14. Discrepancy report

**On screen.** Step 7 shows:

- counts per workbook and sheet: rows, errors, warnings;
- the issues, which can be filtered by workbook, sheet and severity;
- the tally table, with a difference column and a drill-down per scheme or deposit type.

**Download.** **Download discrepancy report** returns `Onboarding-<BrCode>-<yyyyMMdd-HHmm>.xlsx`, built with
`ReportWorkbook`:

| Sheet | Columns |
|---|---|
| Summary | Society, BrCode, Cut-over date, Position date; per workbook: file name, uploaded by and at, template version, rows, errors, warnings, status; overall status |
| Errors | Workbook, Sheet, Excel Row, Column, Value, Issue Code, Message, How to Fix |
| Warnings | as Errors, plus Acknowledged By and Acknowledged At |
| Tally | Rule, Ledger Code, Ledger Name, Ledger Opening (B1), Sub-ledger Total, Difference, Source Sheets, Rows Counted, Status (Agrees / Differs / Not in books) |
| Tally Detail | Ledger Code, Scheme or Deposit Code, Rows, Total: the breakdown that helps find which scheme a difference sits in |

**Rules for the report.**
- **Row numbers** are the workbook's Excel row numbers, as `EcsRecoverySheetReader` reports them, so the society can
  go straight to the cell.
- **Masking.** Aadhaar is shown as `XXXX XXXX 1234` and PAN as `XXXXX1234X`, both on screen and in the file.
- **Re-download.** **Download my upload** returns each workbook exactly as last uploaded, so corrections start from it.

Issue codes take the form `ONB-<sheet>-<nnn>`, so that support and the help guide can refer to them. Examples:

| Code | Message |
|---|---|
| ONB-S2-004 | Ledger `L045` is used as the principal ledger of scheme `SL` and as a member suspense ledger. A ledger can control one kind of balance only. |
| ONB-B1-002 | Debits total 4,12,56,780.00 and credits total 4,12,55,780.00; the trial balance differs by 1,000.00. |
| ONB-M1-011 | Row 214: Pay Office Code `HO2` is not in Setup sheet S3. |
| ONB-M5-003 | Row 87: member `003712` already has a THRIFT row on row 54. |
| ONB-L1-007 | Row 19: Principal Overdue 12,000.00 is more than Principal Outstanding 9,500.00. |
| ONB-L1-009 | Row 33: Interest Calculated Up To 15-04-2026 is after the position date 31-03-2026. |
| ONB-T5-002 | Row 5: deposit `1100410000123` already backs loan `RDL0007` (row 3). |
| ONB-TALLY-R4 | Ledger `L026` THRIFT DEPOSIT: opening 1,84,62,300.00, members' balances 1,84,60,800.00, difference 1,500.00. |

## 15. Staging and commit

### 15.1 Staging

Nothing reaches the live tables before commit. Uploads go into onboarding tables, all carrying `brcode`:

| Table | Purpose |
|---|---|
| `onb_session` | One per society: `onb_id`, `cutover_date`, `position_date`, `yr_id`, `status` (§3.4), created / completed by and at, declaration name, designation and time, platform-only rule overrides (`jsonb`) |
| `onb_upload` | One per upload: workbook, template version, file name, SHA-256, file bytes, uploaded by and at, row / error / warning counts, `is_current` |
| `onb_row` | One per data row: `upload_id`, sheet, Excel row, key text, `data jsonb`. This single generic table is used instead of about 30 typed ones; the typed shape lives in C# (§17, item 8). |
| `onb_issue` | `onb_id`, `upload_id`, sheet, Excel row, column, masked value, severity, issue code, message, acknowledged by and at |
| `onb_tally` | Each tally run: rule, ledger, opening, sub-ledger total, difference, status |
| `onb_audit` | Event log: invite, logins, uploads, verify runs, acknowledgements, commit, reopen |

Re-uploading a workbook marks the previous upload `is_current = false` and replaces its staged rows. Uploaded files are
kept for audit until the retention period ends (§19, P12).

### 15.2 Commit

**Complete onboarding** is allowed when all of these hold:

- the user is Admin of the branch;
- the session is `VERIFIED`, with no upload newer than the last verify;
- every warning is acknowledged;
- the declaration is filled in.

**Before writing.**

1. Open **one** database transaction.
2. Re-read the staged rows, and run passes 1–3 again inside the transaction. Any error or difference stops the commit
   and rolls back.

**Writing.**

3. Allocate ids **in memory**, per table, with `BranchScopedId.Next(brCode, MAX within brcode)`, as
   `EcsDemandIdAllocator` does. This also applies to `mem_payable_master`, whose shared adder is global.
4. Insert, in this order:
   1. Setup: `fin_ledger_grp`, `fin_ledger`, `map_general` (the society's single row), `map_banks`,
      `map_suspenseaccounts`, `refer_data`, `deposit_masters`, `deposit_roi_templates`, `loan_schemes` (with the rule
      columns), `loan_roi_template`, `termdeposit_schemes`, `termdeposit_roi_template`, `termdeposit_fctemplate`,
      `termdeposit_loaneligibletemplate`, `mem_collection_priority`, `pay_gen_info`, `pay_components`, `pay_template`.
   2. `fin_ledger_trn` for the year of C.
   3. Members, then `mem_trn` (share, dividend, suspense) and `mem_payable_master`.
   4. `deposit_options`, `deposit_trn`.
   5. Member loans.
   6. Term deposits and their holders; loans on deposits; liens.
   7. Employees, `emp_master`, `pay_component_assignments`, `emp_pf`; staff loans; staff suspense.
5. Stamp every row with:
   - `brcode`;
   - `usr_id` = the committing Admin;
   - `yr_id` = the year of C;
   - `voc_id` = `BranchScopedId.Floor(brCode)` (the "zero id" of rows with no voucher);
   - `voc_status 'V'`;
   - delete flags false;
   - **opening-entry flags true**.
6. Dates:
   - opening rows are dated **P**;
   - origin rows keep their own dates: admission, disbursement (`I` row), deposit value date (FD opening trn row).

**Post-check.**

7. Inside the transaction, recompute the balances from the **live** tables with the application's own readers:
   - `ReportsMemberRepository.GetShareCapitalBalancesAsync`;
   - the loan figures in `EcsLoanRecoveryHandler`;
   - the term deposit balances;
   - `AccountsRepository.StatementLedgers`.

   Compare them with §13 and roll back on any difference. This catches a loader that wrote what was staged but not
   what the application reads.

**Finish.**

8. Set `gen_bank_name.is_onboarding_complete = true` and `onb_session.status = 'COMPLETE'`, write `onb_audit`, and
   commit.

### 15.3 What each sheet writes

| Sheet | Tables written |
|---|---|
| S1–S11 | as listed in §6 |
| B1 | `fin_ledger_trn` |
| M1 | `mem_master` |
| M2 | `mem_trn` (type 3) |
| M3a / M3b | `mem_payable_master` (type 1), `mem_trn` (type 3, `intcalc_amt`) |
| M4 | `mem_trn` (types 1 and 2) |
| M5 | `deposit_trn`, `deposit_options` |
| M6a / M6b | `mem_payable_master` (types 2 and 3), `deposit_trn` (interest) |
| L1, E4 | `loan_master`, `loan_disb`, `loan_roi`, `loan_inst`, `loan_members` (L1 only), `loan_trn` (`I`, `D`, `R`) |
| T1, T2 | `termdeposit_master`, `termdeposit_members`, `termdeposit_trn` |
| T3 | `termdeposit_members` |
| T4 | `loan_master`, `loan_disb`, `loan_roi`, `loan_trn` |
| T5 | `lien`, `lien_trn`, `termdeposit_master.lienmarked` |
| E1 | `mem_master` (type 4), `emp_master` |
| E2 | `pay_component_assignments` |
| E3 | `emp_pf` |
| E5 | `mem_trn` (types 5 and 6) |

### 15.4 Loan opening rows (worked example)

A member loan disbursed ₹2,00,000 on 10-06-2024, 60 instalments of ₹3,334. As at P = 31-03-2026:

- principal outstanding ₹1,26,680;
- principal overdue ₹3,334 (March not recovered);
- interest receivable ₹1,050, calculated up to 31-03-2026;
- no penal.

| Row | `trn_status` | `trn_date` | Figures |
|---|---|---|---|
| 1 | `I` | 10-06-2024 | `disb_amt` 2,00,000; `disb_date` 10-06-2024; `intcalc_date` 10-06-2024 |
| 2 | `D` | 31-03-2026 | `prl_sched` = `prl_dem` = (2,00,000 − 1,26,680) + 3,334 = **76,654**; `intcalc_amt` 1,050; `intcalc_date` 31-03-2026; `due_date` 31-03-2026; `demand_id` = zero id |
| 3 | `R` | 31-03-2026 | `prlcoll_amt` = 2,00,000 − 1,26,680 = **73,320** |

The application then reads:

| Figure | Rule | Result |
|---|---|---|
| Principal outstanding | Σ disb − Σ prlcoll | 2,00,000 − 73,320 = **1,26,680** ✓ |
| Principal overdue | Σ prl_dem − Σ prlcoll | 76,654 − 73,320 = **3,334** ✓ |
| Interest receivable | Σ intcalc − Σ intcoll | **1,050** ✓, with new interest accruing from 31-03-2026 |

If the member had instead paid ₹5,000 in advance, `prl_dem` would be 73,320 − 5,000 = 68,320. Overdue would then come
out as −5,000, which the application reads as principal paid in advance.

`int_application 1` (interest on principal that is not overdue) reads Σ `prl_dem`, so carrying the overdue in
`prl_dem` keeps that rule correct too.

### 15.5 As built (steps 1 and 2)

Steps 1 (Setup, S1–S11) and 2 (Ledger openings, B1) run end to end as far as staging: template, upload, passes 1 and 2,
R14, the issue list, the discrepancy report and *Download my upload*. **Nothing is written to live tables.** Not built yet:
workbooks 3–6, tally rules R1–R13 and `onb_tally`, acknowledging warnings, Verify, the declaration, the commit, the platform
create-society step and rule overrides. Where the code departs from §3–§15.1:

- **Cut-over.** Until the platform step exists, C is the `from_date` of the claims' `YrId` in `fin_yr_master` (a 1 April
  go-live) and P = C − 1. The session is created when the society's Admin first opens `/onboarding`
  (`api/onboarding/Session`). A Maker or Checker sees the steps read-only and creates nothing.
- **Pre-fill.** The Setup template is filled from a *template society*, `appsettings` `Onboarding:TemplateBrCode` (default
  `11005`), not from the society's own masters. Its ids become short codes: `G1` for groups, the ledger's own `led_no` when
  that is unique (else `L` + a running number), `PO1`, `D1`, `LS1`, `TS1`. The pre-fill is a starting point. 11005's own
  data fails some checks, which is expected: `map_suspenseaccounts` ids that point at unrelated ledgers, banks without an
  account number, a period unit `H`, loan schemes without an interest ledger, `pay_template` without a WEF.
- **Ledger openings template** lists the ledgers of the staged Setup (code and name) in S2 order and is offered only once
  Setup has no errors.
- **Raw staging.** `onb_row.data` holds each cell as the raw string read (dates `yyyy-MM-dd`, numbers in round-trip
  form); typing is redone on every check. After every upload the whole session is re-validated from staged rows, so a
  new Setup re-checks the staged Ledger openings without their file. The sheet layout (columns found, unknown headers,
  merged cells, row count) is kept in `onb_upload.sheet_columns`.
- **Keys.** `onb_session`, `onb_upload` and `onb_audit` use `BranchScopedId` (brcode × 10⁷ + n). `onb_row` is keyed
  (`upload_id`, `sheet`, `excel_row`) and `onb_issue` (`onb_id`, `issue_no`): both are rewritten on every upload, and a
  running id would run out. Acknowledgements (not yet settable) survive a re-upload when code, sheet, row, column and
  value are unchanged.
- **Column lengths** are the database's, not §6's where they differ.
- **S10b.** Heads `LP1`–`LP3` are in the list (spec 13 appropriates them; the migrated data has them). `LPA` takes no code:
  it covers every open loan with no line in the demand.
- **S11a.** A `PERCENTAGE` component without a Basis is a **warning**, not an error. Payroll carries `calculation_basis` but
  does not compute from it, and the template society's percentage components have none. S11c also takes `BLOOD_GROUP`.
- **Settings sheets** (S10a, S11b) have a third column, *Rule*, written by the template as guidance and ignored on upload.
- **Rate bands** (S8) must not overlap within scheme, WEF and period unit.
- **R14** is skipped while any B1 row failed pass 1, so a typing slip does not also report a false difference. Its issue
  carries sheet `B1`. B1's references to S2 are checked only when a Setup is staged.
- **Issue codes:** `ONB-<sheet>-001`…`012` are the generic file and row checks of §12.2 (`003` unknown column and `008`
  unknown setting are warnings); `020` upwards are the sheet's own rules; `030` / `031` an unknown code or a ledger of the
  wrong class; `ONB-S2-040` a ledger controlling two kinds of balance; `ONB-TALLY-R14` the trial balance.
- **Code.** The rules are pure classes in `BusinessLogic/Onboarding/`, checkable without a database:
  `OnboardingSchema` (every workbook, sheet and column), `OnboardingWorkbookReader`, `OnboardingValueParser`,
  `OnboardingValidator`, `OnboardingTemplateWriter`, `OnboardingReportWriter` and `OnboardingTemplateDefaults`.
  Multi-sheet `.xlsx` (drop-downs, frozen header, hidden `_template`) is `Utility/MultiSheetWorkbook` with
  `ReportWorkbook.Write(IReadOnlyList<ReportSheet>)`; still no package.
- **Deferred to the commit slice:** mapping `BULLET` to `inst_type` (0 in the live loan engine, 4 in §6).

## 16. After completion

**The full application.** The society gets the full menu and the dashboard. The first business day is C.

**What the Admin does next.**
1. Performs **Day Begin** for C.
2. Creates Maker and Checker users (spec 28; blocked until now by the gate).
3. Checks the opening position in the regular reports: Members List, Ledger outstanding (audit report 83), Balance
   Sheet as at P.

**Onboarding pages.** `/onboarding` remains available to the Admin **read-only**, to view the tally, the discrepancy
report and the uploaded files.

**Re-opening.**
- **Who and when.** Only the platform team can re-open, and only while the society has **no voucher and no staged
  transaction**.
- **What it does.** Re-open deletes every row the commit wrote (they are identifiable by `brcode` and the
  opening-entry flags) and sets the flag back to false.

**Corrections after go-live.** Corrections found later (for example, audit adjustments to the previous year) go
through the regular journal and member-transaction screens, not through onboarding (§19, P12).

## 17. Code changes the build will need

Listed so the size of the work is visible. **None of this is done by this spec.**

1. **`specs/ecs-extension/37-onboarding.sql`** (additive, idempotent, run on every database):
   - `gen_bank_name.is_onboarding_complete boolean not null default true`;
   - the `onb_*` tables (§15.1).
2. **Spec 27 changes** (`SocietyOnboardingController`, `SocietyAdminOnboarding.razor`):
   - login id = the e-mail address; e-mails are unique across users (§19, P10);
   - create the society, `fin_yr_master`, `business_day`, `onb_session` and the flag = false;
   - drop the "No society data is loaded" refusal for a society with an onboarding session;
   - a typeable password (16 characters from an alphabet without look-alike characters, meeting the 12-character
     policy) instead of 36 base64 characters;
   - e-mail text that mentions onboarding;
   - an onboarding status column on the platform page.
3. **`JwtAuthenticationHandler`**: return a clear 4xx message instead of a 500 when the year or calendar is missing.
4. **`Program.cs`**: the onboarding gate (§4.2), and add `/_blazor` to the allowed paths.
5. **Auth on the client**:
   - `UserInfoDto.IsOnboardingComplete`, filled by `AuthController.Me`;
   - the claim in `CookieAuthStateProvider` and `Utilities.GetUserInfoDtoFromASP`;
   - `Login.razor` routing;
   - `MainLayout` hides `NavMenu` when the flag is false.
6. **UI**: `OnboardingLayout.razor` and `Pages/Onboarding/Onboarding.razor`, with one component per step.
7. **API and wiring** (Admin unless stated):
   - `OnboardingController` (`api/onboarding/Session`, `Template/{workbook}`, `Upload/{workbook}`, `MyUpload/{workbook}`,
     `Issues`, `Acknowledge`, `Verify`, `Report`, `Commit`, and `Reopen` for platform only);
   - `IOnboardingHandler` / `OnboardingHandler`, `IOnboardingRepository` / `OnboardingRepository`;
   - `UnitOfWork` wiring in its three places;
   - `AddScoped` in `Infin8.Coapp.UI/Program.cs`;
   - a platform endpoint to edit the rule-column overrides (§6).
8. **Pure classes**, DB-free so they can be checked by hand like `EcsDemandCalculator`:
   - `OnboardingSheetSchema`: the column definitions, the single source for the template writer, the reader and the
     `Instructions` sheet;
   - `OnboardingSheetReader`: multi-sheet ExcelDataReader, headers found by name as in `EcsRecoverySheetReader`;
   - `OnboardingTemplateWriter` (on `ReportWorkbook`);
   - `OnboardingValidator`;
   - `OnboardingTally`;
   - the commit writer with an in-memory allocator.
9. **Schema additions for ledger mapping and ids:**
   - `deposit_masters.interest_payable_led_id`;
   - `loan_schemes.intrecled_id` and `intrecresled_id`;
   - `termdeposit_schemes.intpayableled_id` (shared with spec 36);
   - widen `deposit_trn.pble_master_id` from `integer` to `numeric(12)`, and change the entity from `int` to `decimal`.
10. **Spec 12, first demand.** The "previous demand posted" guard must accept a society whose first demand falls after
    C, with no earlier demand.
11. **Number continuation.**
    - `NewAccountNoRepository.NewMemberNoAsync` builds brCode + type digit + counter. For an onboarded society it must
      continue from the highest numeric Member No loaded (for example `003714`).
    - Loan and deposit numbers already continue from the highest number in the scheme. Check that this still holds.
12. **Share face value**: turn the constant `ShareFaceValue = 10` (`ReportServices/Exports/MemberRegisterExport.cs`)
    into a per-society setting (S10a).
13. **Go-live blockers outside onboarding.** `TransactionsHandler.SaveTransaction` cases 3 and 4 (member suspense) and
    26 and 27 (deposit receipt and payment) post nothing today. Loaded suspense and deposit balances cannot be settled
    through Member Transaction until they do.

## 18. Decisions proposed

| # | Decision |
|---|---|
| D1 | The workbooks carry the opening position only; no history (decided by the reviewer). |
| D2 | Masters come from the Setup workbook. Rule columns come from the ECS default and only the platform team can change them (decided by the reviewer). |
| D3 | The position date is C − 1. Opening rows are dated P; origin rows keep their own dates (§15.2, step 6). |
| D4 | Mid-year cut-over: the trial balance at P, including year-to-date income and expenditure, becomes the year's opening. |
| D5 | One `.xlsx` workbook per wizard step, generated for the society, with a `Lists` sheet and a version check. |
| D6 | The society's existing Member, Employee, Loan, Deposit and ledger numbers are kept. |
| D7 | Uploads are staged in `onb_*` tables. One transaction commits everything and re-checks it against the application's own readers; nothing is live before then. |
| D8 | The tally has zero tolerance at the paisa and no override. |
| D9 | Errors block. Warnings block until acknowledged, and each acknowledgement is recorded. |
| D10 | `gen_bank_name.is_onboarding_complete` defaults to true, so live banks are unaffected. It is read live on every request, not from the token. |
| D11 | The gate is enforced in server middleware (pages and `/api`). The client only adds the minimal layout. |
| D12 | One dividend payable ledger and one interest payable ledger per deposit type. A society that keeps a ledger per year merges them in B1 (the payment posts to `map_general.dividend_led_id`). |
| D13 | The opening-entry flags are set true on every onboarded row. Nothing reads them, but they let re-open and audit find the rows. |
| D14 | A loan's opening is written as `I`, `D` and `R` rows (TSIS pattern, §15.4). |
| D15 | `loan_master.san_amt` = the disbursed amount, because sanction eligibility and disbursement recoverables still read `San_Amt` − Σ `PrlColl`. |
| D16 | An RD is written as one trn row, so the TSIS double count cannot recur. |
| D17 | The login id is the admin's e-mail address. |
| D18 | Re-open is for the platform team only, and only before any voucher exists. |
| D19 | Aadhaar and PAN are masked in every output. Uploaded files are kept for a fixed period, then purged. |

## 19. Points for review

| # | Point | Proposal |
|---|---|---|
| P1 | A mid-year cut-over: how should the calendar days of the year before C be marked, so that Day Begin starts at C and the Day End checks do not look for them? | Mark them `H` and confirm with `CalendarHandler`. |
| P2 | Do ECS books carry interest receivable and an overdue interest reserve at 31 March, and is the pair reversed on 1 April? If it is reversed, the openings are 0 and R7/R8 do not apply. | Keep both ledgers optional (§13.3). |
| P3 | Family welfare interest (`pbletype 3`) is "fund sharing" in TSIS: `receipt_amount` = FWD and `interest_calculated_amount` = FWD + FWS. Is loading only the unpaid amount enough? | Load the unpaid amount only; confirm against the dividend module when it is built. |
| P4 | Sureties: `loan_members` exists but ECS never writes it; ECS sanction copies `mem_master.suretymem_id`. Which one do reports read? | Write both: `loan_members` per loan, and `suretymem_id` when the borrower has none. |
| P5 | Interest payable for OTHER deposit types (for example Surety Relief Fund) has no `pbletype`. | Refuse interest payable for OTHER until a type is agreed. |
| P6 | PF: how many ECS keep the fund themselves, and how many remit to EPFO? | E3 optional, controlled by S11b. |
| P7 | Mid-year joiners need year-to-date interest paid per member (TDS, 15G/15H) and year-to-date salary (Form 16). | Leave out (D1); add a small YTD sheet later if asked. |
| P8 | Can the same person be both an employee and a member? | Two `mem_master` rows with different numbers, as today. |
| P9 | Member photos and signatures. | A later optional ZIP upload, with files named `<Member No>.jpg`. |
| P10 | One admin e-mail per society. Can an e-mail be the admin of two societies? | No; e-mail is unique across `users`. |
| P11 | Limits: 10 MB per file and 50,000 rows per sheet. Are these enough for the largest ECS? | Confirm against the largest society on the roll. |
| P12 | Retention of uploaded files (they hold Aadhaar and PAN). Corrections after go-live (audit adjustments): journal only, or a limited re-open? | Keep files 1 year after completion; corrections by journal only. |
| P13 | Religion and community are mandatory on the member screen but often missing in society registers. Duplicate PAN or Aadhaar: warning or error? | A "Not stated" reference row; duplicates as warnings. |
| P14 | Should the commit need a second person (a second Admin, or the platform team) to approve it, as Maker/Checker does elsewhere? | Yes, the platform team: one click on its page after the society's declaration. |

## 20. Items not in the onboarding brief (for review)

The brief lists members, loans, deposits, employees and the books. The items below are not in it, but the
application needs them, or an auditor will ask for them. Each is already provided for above unless it says otherwise.

1. **Society setup masters.** The tally can only tie a member's balance to a ledger if the scheme or deposit type names
   that ledger. The Setup workbook (§6) therefore comes first: chart of accounts, schemes, rates, deposit types, pay
   offices, collection priority, payroll components and settings.
2. **Financial year and business calendar before the first login.** Today login fails without them, and the invite
   refuses a society with no members (§2.1). The platform creates both when it creates the society (§3.1).
3. **Member deposits other than thrift and family welfare.** Branch 11005 also has a **Surety Relief Fund**. M5 takes
   any deposit type.
4. **Each member's monthly subscription (deposit option) and deposit arrears.** The monthly demand needs both (M5).
5. **Pay office, basic pay, date of birth and date of retirement** for each member. Demand and recovery group members by
   pay office. Percentage deposits use basic pay. Loan sanction works out retirement from the date of birth (M1).
6. **Sureties of existing loans** (L1).
7. **Principal overdue, principal paid in advance and penal interest**, not only interest receivable. Also the "calculated
   up to" dates, so the application neither charges interest again nor misses it (L1, T1, T2, T4).
8. **Demand in transit at cut-over.** The last salary recovery before C must be received and appropriated in the old
   system before the position is taken. Whatever is not recovered enters as overdue or arrears. Otherwise the first
   demand in the application double-charges it.
9. **Liens** that link loans on FD and RD to the pledged deposits (T5). Without them a pledged deposit could be refunded.
10. **Joint holders, nominees, payout mode and the last payout date** of FDs and RDs (T1–T3).
11. **Staff security deposit** (scheme type S) and **cash certificates** (type C), both on T1.
12. **Closed and expired members who still have dues** (share refund, dividend, suspense). They must be loaded so that
    the dues can be paid (§8).
13. **Collection priority and the excess-recovery ledger** used by recovery appropriation (S10, spec 13).
14. **Payroll start**: the last salary month paid, DA %, PF %, PF interest rate and the payroll ledgers (S10a, S11).
15. **Dividend and deposit-interest years and rates**, and the share face value. The application assumes ₹10 today
    (§17, item 12).
16. **Bank reconciliation at P.** The bank ledgers carry the book balance. Cheques issued and not presented, and
    deposits not yet credited, are not loaded. *Not provided for:* the proposal is to attach the bank reconciliation
    statement as a PDF at step 8 for the record, with no tally.
17. **Year-to-date figures for mid-year joiners**: interest paid on deposits (TDS, 15G/15H), dividend paid, and salary
    and PF for staff (Form 16). *Not provided for* (D1, P7).
18. **Investments, fixed assets and the depreciation register.** These are loaded only as ledger balances in B1. *Not
    provided for:* no investment or asset register exists in the application, so confirm that ledger balances are
    enough.
19. **Share certificate numbers and number of shares.** There is no column for either today; they are checked, not
    stored (M2).
20. **Audit status of the previous year.** A society going live on 1 April usually has not closed its audit. The audited
    figures may differ from the openings loaded. The proposal is to correct by journal after go-live (P12).
21. **A signed certificate.** The Secretary (and President) certify that the openings agree with the final or audited
    balance sheet at P. The declaration at step 8 records who certified, and the proposal is that a scanned copy is
    attached there. A second approval by the platform team is proposed (P14).
22. **Personal data in the workbooks** (Aadhaar, PAN, bank accounts): who may download the uploads, masking, and how
    long files are kept (D19, P12).
23. **The invite credentials.** The temporary password is about 36 base64 characters, which is impractical to type from
    an e-mail. A shorter random password meeting the policy is proposed (§17, item 2).
24. **Users after onboarding.** Makers and Checkers are created by the Admin only after completion (spec 28). Until then
    the Admin is the only user (§16).
25. **Going live after the commit.** The Admin performs Day Begin for C. The first ECS demand needs the spec 12 guard
    relaxed (§17, item 10). Suspense and deposit settlement through Member Transaction needs `TransactionsHandler`
    cases 3, 4, 26 and 27 completed (§17, item 13).

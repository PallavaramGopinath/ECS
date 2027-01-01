# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A core banking / back-office system for Indian cooperative societies, built for **PCARDB** (Primary
Cooperative Agriculture and Rural Development Banks) and currently being extended to also serve
**ECS** (Cooperative Employees' Thrift and Credit Societies) from the same codebase.

Modules: Members (share capital, dividend, demand/collection), Loans (jewel, on-FD, on-RD, sector
loans), Term Deposits, Accounts/Ledgers, Lockers, Payroll/PF, day-process (day begin/end, financial
year), and ~58 RDLC reports.

Blazor Web App on .NET 10, EF Core 10 + Npgsql against PostgreSQL. See `specs/ecs-extension/` for the
in-flight ECS design decisions.

## Commands

```bash
# Build (solution = 9 projects; does NOT include Infin8.Coapp.API — see Gotchas)
dotnet build Infin8.Coapp.sln

# Run the app -> https://localhost:7073 (or http://localhost:5247)
dotnet run --project Infin8.Coapp.UI
```

Requires a PostgreSQL instance matching `ConnectionStrings:CSISDatabase` in
`Infin8.Coapp.UI/appsettings.json`.

**There are no tests, no test project, and no CI workflow.** Verification is manual: build, run, and
drive the affected screen. Do not claim a change is verified on the strength of a successful build.

**Build a baseline before you start.** HEAD compiles clean, but the working tree usually carries a
large uncommitted feature branch that may not. Run `dotnet build` first so you don't attribute
pre-existing errors to your own change. Expect ~199 warnings at HEAD; that is the normal baseline.

## Architecture

Five layers, strictly one-way:

```
Blazor page (UI.Client)  --HttpClient-->  Controller (UI/Controllers)
   -->  Handler (BusinessLogic)  -->  IUnitOfWork  -->  Repository  -->  CSISContext (EF Core)
```

**`Infin8.Coapp.UI.Client` references only `Dto` and `Utility`** — the `BusinessLogic` project
reference is deliberately commented out in its `.csproj`. Client pages therefore *cannot* inject
handlers; they must go over HTTP to a controller in `Infin8.Coapp.UI/Controllers/`.

| Project | Role |
|---|---|
| `Infin8.Coapp.UI` | Blazor host + all live API controllers + `Reports/*.rdlc` |
| `Infin8.Coapp.UI.Client` | WASM pages and components (where new pages go) |
| `Infin8.Coapp.BusinessLogic` | 121 `*Handler` + `I*Handler` pairs |
| `Infin8.Coapp.Repository` | 124 repositories, `UnitOfWork`, `CSISContext` |
| `Infin8.Coapp.Models` / `.Dto` | 162 EF entities / 365 DTOs and VMs |
| `Infin8.Coapp.Utility` | static helpers, enums, `AppState` |
| `Infin8.Coapp.ReportServices` | one live method: `MicrosoftReport.CreateLocalReport` |

### Adding a feature — the full vertical slice

1. Entity in `Models/` (if new) — see entity conventions below.
2. `DbSet<T>` in `Repository/CSISContext.cs`.
3. Repository in `Repository/Concrete/` + interface in `Repository/Interface/`. Interfaces do **not**
   extend `IRepository<T>`; only hand-written methods are visible to callers.
4. Wire into `UnitOfWork` in **three** places: interface property in `Interface/IUnitOfWork.cs`,
   private backing field, and the lazy `=> _x ??= new XRepository(_context)` property.
5. Handler + interface in `BusinessLogic/`.
6. Register the handler in `Infin8.Coapp.UI/Program.cs` as `AddScoped`.
7. Controller action in `Infin8.Coapp.UI/Controllers/`.
8. Razor page in `Infin8.Coapp.UI.Client/Pages/` with `@rendermode InteractiveWebAssembly`,
   `@attribute [Authorize(Roles = "...")]`, and `@inject HttpClient`.
9. Insert `Menu_Main` / `Menu_Sub` / `Menu_Forms` **database rows** to make it reachable. The nav menu
   is DB-driven (`Voc_Status == "V"`, not soft-deleted), not route-scanned. Two traps:
   - It is filtered by **role only**. `MenuMainRepository` accepts `brCode` and never uses it, despite
     all three tables having a `BrCode` column. `Menu_Main.Role` is a single string, not a list — use
     `'All'` or duplicate the row to expose an item to more than one role.
   - `Menu_Forms.Form_Name` becomes the href via `formName.ToLower().Trim().Replace(" ", "-")`, so it
     must slugify to your `@page` route. Any other punctuation (`/`, `_`, `&`) produces a broken link.

Without step 9 the page is reachable only by typing its URL.

### Repository shape

Every repository opens with this downcast accessor (122 of 124 files) — copy it verbatim:

```csharp
public class LoanTrnRepository : Repository<Loan_Trn>, ILoanTrnRepository
{
    public CSISContext CSISContext => (CSISContext)Context;
    public LoanTrnRepository(DbContext context) : base(context) { }
}
```

### Handler shape

```csharp
readonly IUnitOfWork _unitOfWork;
public LoanTrnHandler(IUnitOfWork unitOfWork) { _unitOfWork = unitOfWork; }
```

Handlers never inject individual repositories — everything is reached via `_unitOfWork.X`. The
contract is: **repositories mutate the change tracker, handlers call `_unitOfWork.CompleteAsync()`.**
Multi-aggregate writes need an explicit `BeginTransaction()` / `Complete()` / `CommitTransaction()` /
`RollBack()`; only 11 of 121 handlers do this today.

### LINQ convention

Query syntax in the **repository** layer (complex joins/groups against `DbSet`); method syntax in the
**business-logic** layer (over already-materialised in-memory collections). No file mixes both in one
expression.

## Entity conventions

Models are attribute-only POCOs. **There are no navigation properties anywhere** — no `virtual`, no
`ICollection<>`, no `[ForeignKey]`. All relationships are manual LINQ `join`s. Do not add navigation
properties expecting lazy/eager loading; there is no FK metadata behind them.

Every new entity needs:

- `[Key]` on the PK. `decimal` for transactional/master tables, `int` for small reference tables.
- `public string? BrCode { get; set; }` — branch/tenant discriminator, on 149 of 162 entities.
- `Usr_Id` / `Yr_Id` (`decimal`) for user-created or year-scoped rows.
- A soft-delete bool with a **module-specific prefix**, not a shared `IsDeleted`: `Loan_Delete`,
  `TrnTr_Delete`, `MemTrn_Delete`, `JL_Delete`, …
- For voucher-participating rows: `Voc_Id` plus `public string? Voc_Status { get; set; } = "V";`
  (`"V"` = valid/verified, the literal used everywhere).

Money is `double`, not `decimal`. IDs are `decimal`.

**IDs are generated application-side via MAX+1**, not by DB sequences — see `Repository/Concrete/MaxId.cs`
and `LoanTrnRepository.cs`. New transactional entities must follow this to match existing data.
A branch-scoped id is the branch code plus a 7-digit number: take the last id with
`table.LastIdInRangeAsync(brCode, x => x.Id)` (`Repository/Concrete/BranchIdRange.cs`), then `BranchScopedId.Next`. Never
take the maximum over `x.BrCode == brCode`: branches own rows numbered outside their range, and one such row makes the
range look exhausted ("The seven-digit ID sequence for society … is exhausted").

**`BrCode` filtering is manual and unenforced.** There are zero `HasQueryFilter` calls in the
solution, so nothing stops a query reading across branches. Write the `BrCode` predicate by hand on
**every alias** in **every** join. Several existing queries omit it — do not copy those.

## Database

**DB-first / externally managed.** There are no EF migrations, no `ModelSnapshot`, no `.sql` files, and
no `dotnet-ef` tooling reference. Adding a column means editing the POCO *and* applying the DDL to
PostgreSQL out of band. PCARDB is live, so schema changes must be additive and backward-compatible.

`CSISContext.OnModelCreating` calls `UseLowerCaseTableAndColumnNames()`, which **lowercases**
identifiers — it does not snake_case them. `Loan_Trn` → `loan_trn`; `IsAccountClosed` →
`isaccountclosed`. Underscores in DB names come from the C# property names already containing them.
Any new fluent configuration must be added *before* that call or it won't be lowercased.

Raw SQL is used in ~24 places via `Database.SqlQueryRaw<T>` / `ExecuteSqlRawAsync` with
`NpgsqlParameter`. Never add double-quoted mixed-case identifiers — unquoted identifiers fold to
lowercase, which is what the schema uses.

Npgsql legacy timestamp behaviour is switched on in the `CSISContext` constructor, so `DateTime` maps
to `timestamp without time zone`. Don't introduce `DateTimeOffset` or UTC-kind assumptions.

Transaction dates come from the **business day** (`Calendar` per `BrCode`, set by Day Begin), not
`DateTime.Now`.

## Auth and session context

Login issues a JWT stored in an **HttpOnly** cookie, so the WASM client cannot read it directly. It
instead calls `api/Auth/me`, and `UI.Client/Providers/CookieAuthStateProvider.cs` rebuilds a
`ClaimsPrincipal` from the response. Every page reads context the same way (~90 call sites):

```csharp
@inject AuthenticationStateProvider AuthenticationStateProvider
...
var userInfoDto = await Utilities.GetUserInfoDtoFromASP(AuthenticationStateProvider);
brCode = userInfoDto.BrCode!;
transaction.Yr_Id = userInfoDto.YrId;
transaction.Transaction_Date = userInfoDto.CurrentDate;   // the business day
```

There is no ambient/cascading context — `BrCode`, `YrId` and `CurrentDate` are threaded explicitly
into every URL and handler call. Read context from claims, never from `AppState`.

`SocietyType` is populated by `api/Auth/me` (from `Gen_Bank_Name.Bank_Type`) and added as a claim by
`CookieAuthStateProvider` — deliberately *not* baked into `JwtService.GenerateAccessToken`, to keep
the live login path and JWT signature untouched.

Two traps here:

- **`userInfoDto.CalendarStatus` is always null.** It is minted into the JWT but dropped at every read
  layer (`ControllerExtension.cs`, `CookieAuthStateProvider`, `GetUserInfoDtoFromASP`). Existing code
  assigns it anyway.
- **`CurrentDate` is frozen in the token.** A Day Begin / Day End performed mid-session is not
  reflected until re-login. Only the `DayProcess` screens query `api/BusinessDay/*` live. For an ECS branch the server
  ends such a session (spec 46, below).

## ECS extension (in flight)

Institution type is **not** a new entity — it reuses `Gen_Bank_Name.Bank_Type` (`1` = PCARDB,
`2` = Cooperative Housing Society, `3` = ECS, `0`/other = Unknown, treated as PCARDB so existing
visibility never regresses). See `specs/ecs-extension/07-loan-type-society-type.md`.

Loans use the existing single-table loan engine and its `Loan_Type` discriminator; values 1–9 are
frozen (live data depends on them). ECS loans are all `Loan_Type 1`, differentiated by `Scheme_Id`;
10–12 retired. Product-specific behaviour comes from rule columns on `loan_schemes`, never from a
scheme's id or name. `Loan_Type 6` is Farm Sector (PCARDB) or Housing (Housing Society) — label it via
`LoanCategoryPolicy.GetDisplayName`, never hard-code it.

- `Utility/LoanCategory.cs` — the single source of truth for `Loan_Type`.
- `Utility/LoanCategoryPolicy.cs` — per-society allow-list behind `IsAllowed(category, institution)`
  (the editable visibility policy) plus `GetDisplayName(category, institution)`.

Gating exists on four pages, all under `Pages/Products/`, all keyed off:

```csharp
institution = userInfoDto.SocietyType.ToInstitutionType();
```

`ECSLoanSanction.razor` (`/ecs-loan-sanction`) is the reference implementation for a whole-page ECS gate — note its
`isReady` guard, which stops the "ECS only" warning flashing before the claim has been read. The same
whole-page gate is copied into `ECSLoanSanctionList.razor` and `ECSLoanDisbursement.razor` (`/ecs-loan-disbursement`).
`Loanproducts.razor` and `LoanProductsCreate.razor` instead filter a category collection through
`LoanCategoryPolicy.IsAllowed`; `LoanProductsView.razor` only uses the institution for labels.

Caveats: gating is **mostly client-side**. Only `LoanSanctionController` checks the institution on the
server (its `IsEcsAsync` looks up `Gen_Bank_Name.Bank_Type` for the claims `BrCode`, since the JWT carries
no `SocietyType`) — this covers sanction save/list/delete, the disbursement endpoints
(`DisbursementPreview`, `Disburse`) and `RecoveryLoans`; other ECS-only endpoints have no server-side check. ECS disbursement
allocates ids with its own in-memory MAX+1 allocator (`EcsLoanDisbursementRepository`) because the shared
add-methods collide when one transaction adds several rows to a table — see spec 10 §13.2. Nav-menu gating is deliberately deferred (no menu rows added), so ECS pages are reachable only
by URL. `specs/ecs-extension/03`–`05` (the three ECS products, all schemes under `Loan_Type 1`) are still stubs.

### Member Transaction: search, Issue Bank, narration (spec 45)

Spec: `specs/ecs-extension/45-member-transaction-modifications.md`. Run its `.sql` on **every** database, PCARDB included, before
deploying: `staging_details` / `staging_history` map the new `narration` column, so every staging query fails without it.

- **Receipt side of a bank ledger = the society pays by its own cheque**; payment side = an outside cheque is deposited. So for
  ECS `acc_id` 11 receipts `StagingDetailsHandler.ApplySocietyBankAsync` stores the ledger name as issue bank, in the column *and* in
  `related_account_data`: normal approval reads the JSON, a member cancellation reads the column.
- **Narration.** `staging_details.narration` null = default. `MemberVoucherNarration.Format(reference, edited)` is the one rule: the
  Maker's text plus the line's reference. The cash line and the acc 27 line keep their own. Saved by `PUT api/Staging/Narration`.
- **Box before Initiate.** The page cascades one `MemberEntryNarration`; every account component on it must send
  `Narration = EntryNarration?.Edited` with its staging line, or the Maker's text is lost.
- `AccountTransactionVM.Narration` is the **ledger name** (`Module_Name`); the voucher narration is `Line_Narration` / `Default_Narration`.
- **Checks:** `45-member-transaction-checks.cs` writes to its database; use a disposable `*_test` copy.

### Day Begin (spec 46)

Spec: `specs/ecs-extension/46-day-begin-process.md` (§8 = as built). An ECS society works only on a begun day (`business_day` `B`). Other
societies are not gated.

- **State:** `CalendarRepository.GetDayStateAsync` is the one source (Open / Closed / NoCalendar / Error). An `N` day is never open; don't
  write "`B`, else the first `N`" in ECS code.
- **Server gate:** `UI/Authentication/BusinessDayGate.cs`, called in `Program.cs` after the onboarding gate, live on every request. Closed:
  Admin goes to `/day-begin`, others to `/day-closed`, and only report pages and the endpoints in its lists work. **A new report page or an
  endpoint a report page calls must be on those lists**, or it is refused while the day is closed. Open, but the token has another date: sign in again.
- A refused API call is 409 plus `X-Business-Day-Redirect`, which `TokenRefreshHandler` (WASM) follows. `api/Auth/refresh` refuses to move to a new
  date unless called with `newDay=true`; only do that when the application is reloaded next.
- While closed, the token's `CurrentDate` / `YrId` are those of the **last closed day**.
- **Posting check:** `EcsDayEndRepository.LockWriterAsync` / `LockStagingAsync` refuse any date but the open day. `BusinessDayException`
  text reaches the user; endpoints that post without staging rely on the gate alone.
- `business_day_log` (from `46-day-begin-process.sql`) records who began and ended each day. It is unmapped and skipped when missing.
- **Checks:** `46-day-begin-checks.cs` writes to its database and needs the app running on the same disposable `*_test` copy.

### ECS loan recovery (acc 58, "Loan Receipt")

Not a page: a component on Member Transaction (`/member-transactions`) for `account_transactions.acc_id = 58`.
Spec: `specs/ecs-extension/11-ecs-loan-recovey-component.md` (sic — "recovey" is the committed file name;
§16 lists where the code departs from the draft).

- **Wiring.** `Components/ECSLoan/ECSLoanRecovery.razor` (Maker input) and `ECSLoanRecovery_View.razor`
  (Checker view). The view's name must match `account_transactions.view_component_name` — the DB row says
  `ECSLoanRecovery_View`, with the underscore. `case 58` sits in four switches in `Member_Transaction.razor`
  (`GetComponentName`, the receipt switch, `GetViewComponentName`, the delete switch) and in
  `Checkerboard.razor`'s `GetViewComponentName`. A view component receives only `stagingId` and
  `relatedAccountId` and fetches its own JSON via `api/Staging/GetStagingDetailsById`.
- **Flow.** `GET api/loansanction/RecoveryLoans/{memId}` → `EcsLoanRecoveryHandler.GetRecoveryLoansAsync`
  (BrCode and date from claims; refuses when the token's `CurrentDate` is no longer the branch's open
  business day: the `B` row, else the first `N`). Initiate posts one `staging_details` row with the serialised `DtoEcsLoanRecovery` in
  `Related_Account_Data`. Approval: `TransactionsHandler.SaveTransaction` `case 58` →
  `EcsLoanRecoveryHandler.BuildPostingAsync`, which recomputes everything and adds rows to
  `SaveTransaction`'s own `loanTrnList` / `finVoucherTrns` (no separate allocator: `AddLoanTrnListAsync`
  saves per row, so several loans in one approval do not collide). `TransactionsHandler` now injects
  `IEcsLoanRecoveryHandler` — the one handler-into-handler dependency in the approval path.
- **Two pure calculators, deliberately DB-free so they can be checked by hand.**
  `BusinessLogic/Concrete/EcsInterestCalculator.cs` (segment-wise diminishing product, Σ base × rate × days /
  36500, rounded **once** per head with `AwayFromZero`) and `Utility/EcsRecoveryAppropriator.cs` (penal →
  interest → principal overdue → principal in advance, oldest loan first). The appropriator lives in
  `Utility` so the WASM grid and the server's approval recheck run the *same* code; keep it there.
- **Balances come from `loan_trn`, never `San_Amt`.** Principal outstanding = Σ `Disb_Amt` − Σ `PrlColl_Amt`.
  `EcsLoanSanctionRepository.GetLoanBalancesAsync` now also uses posted disbursements less collections,
  with validity/deletion/branch filters and the whole business day. Share-capital principal uses
  its own query so closed loans with positive principal can be detected rather than omitted.
- **`pi_application` 0 means no penal**, the same as 1 (live schemes carry 0); only 2 and 3 accrue penal or
  stamp `PICalc_Date` (`EcsInterestCalculator.PenalApplies`).
- **Approval errors now reach the Checker.** `SaveTransaction`'s catch used to swallow everything. An
  `EcsRecoveryException` (stale figures, wrong business day, closed/pending loan, non-ECS branch) sets
  `DtoVoucher.Message`; `ApproveStaging` returns it as the 400 body and `Checkerboard.razor` alerts it. Every
  other failure still shows the generic text — throw `EcsRecoveryException` only for messages meant for the user.
- A loan already in a pending (I/M) acc 58 staging line is locked: its JSON is deserialised to find the
  `Loan_Id`s. The approving staging excludes itself from that check.

### ECS RD receipt (acc 2, "RD Receipt")

A Member Transaction component like acc 58: `Components/TermDeposit/RecurringDeposit_Receipt.razor` (Maker) and
`RecurringDeposit_Receipt_View.razor` (view). `account_transactions` acc 2 must carry those two names. Spec:
`specs/ecs-extension/14-rs-receipt-component.md` (§17 lists decisions and departures).

- **Flow.** `GET api/rdreceipt/Rds/{memId}` (`RdReceiptController`, ECS-gated) → `EcsRdReceiptHandler.GetRdsAsync`. Initiate
  stages `DtoEcsRdReceipt`. Approval: `TransactionsHandler.SaveTransaction` `case 2` → `EcsRdReceiptHandler.BuildPostingAsync`,
  which recomputes and adds rows to `termDepositTrnList` / `finVoucherTrns`. `TransactionsHandler` now injects
  `IEcsRdReceiptHandler` too.
- **Rules** are in `Utility/EcsRdReceiptAppropriator.cs` (pure, shared by WASM and server): instalments due, RD pending, TSIS
  monthly penal (`PenalRateForRD` is per month; spec 12 still divides by 12), penal-first whole-instalment appropriation,
  advance on the last RD up to maturity, month-end-preserving `AddMonthsKeepEnd`.
- Penal ledger is the scheme's `PiLed_Id`, instalments `Led_Id`. No post-approval delete exists (none does for any account).

### ECS RD new account (acc 17, "Recurring Deposit New Account")

A Member Transaction component that opens an RD and takes the first instalment: `Components/TermDeposit/RecurringDeposit_Create.razor`
(Maker) and `RecurringDeposit_Create_View.razor`. Spec: `specs/ecs-extension/15-rd-new-account.md` (§18 = settled decisions).

- **Flow.** `api/rdcreate/Setup/{memId}`, `Member/{memNo}` and `Calculate` (`RdCreateController`, ECS-gated) feed `EcsRdCreateHandler`.
  Initiate stages `DtoEcsRdCreate`, with the line amount = one instalment. Approval: `SaveTransaction` `case 17` →
  `BuildPostingAsync`, which recomputes and refuses on any change. It adds the master and members through
  `EcsRdCreateRepository.AddRdAsync` (its own MAX+1 for `TD_Id` / `TDMem_Id`), and the trn and voucher line to
  `SaveTransaction`'s lists. `TransactionsHandler` now injects `IEcsRdCreateHandler` too. One acc 17 line per voucher.
- **Rules** are in `Utility/EcsRdCreateCalculator.cs`, pure and shared by WASM and the server:
  - ROI pick, the same rule as spec 14.
  - Periods are multiples of 12 with an ROI row; the scheme's Min/Max is ignored.
  - Maturity uses TSIS branch (a), each month's interest rounded to a rupee, with the date from `AddMonthsKeepEnd`.
  - Mode-of-operation list 1–12.
- **RD No** = `brCode` + first digit of the scheme id + 7-digit running number (`1100540000001`), allocated at approval. The
  number the Maker sees is provisional. Holders must be `memberstatus = 1`, not expired, not deleted.

### ECS RD refund (acc 10, "Recurring Deposit Refund")

A Member Transaction **payment** component that closes RDs and pays received + interest − pending penal:
`Components/TermDeposit/RecurringDeposit_Refund.razor` (Maker) and `RecurringDeposit_Refund_View.razor`. `account_transactions`
acc 10 must carry those two names — the migrated row said `RecurringDepsit_*`; `specs/ecs-extension/16-rd-refund.sql` fixes it.
Spec: `specs/ecs-extension/16-rd-refund.md` (§18 = settled decisions and departures).

- **Flow.** `GET api/rdrefund/Rds/{memId}` (`RdRefundController`, ECS-gated) → `EcsRdRefundHandler.GetRdsAsync`, which reuses
  `EcsRdReceiptRepository`'s RD list and ROI rows. Initiate stages `DtoEcsRdRefund` with `Payment_Amount` = net payable. Approval:
  `SaveTransaction` `case 10` → `BuildPostingAsync` (recomputes, refuses on any change), then `EcsRdRefundRepository.MarkClosedAsync`
  sets `AccountClosed` without saving. `TransactionsHandler` now injects `IEcsRdRefundHandler` too. One acc 10 line per voucher.
- **Rules** are in `Utility/EcsRdRefundCalculator.cs` (pure, shared): `n = min(instalments paid, completed months, period)`;
  premature interest `D·n(n+1)·ROI/2400` at band ROI − `TD_Type 4` foreclosure rate (as on the value date; no row → 0); matured
  and fully paid = maturity amount − received; penal pending exactly as spec 14 (`EcsRdReceiptAppropriator.Compute`).
- **Blocks:** lien (`LienMarked` / open `lien_trn`), a pending acc 2 or acc 10 line (locks go both ways), an RD in a posted demand
  whose office recovery is not saved, a missing ROI row.
- Cash with penal: the penal is met by an adjustment split of the deposit (then interest) debit, so the cash lines net to the payable.

### ECS loan on RD (acc 14, "Loan on Recurring Deposit")

A Member Transaction **payment** component that lends against a member's open RDs: `Components/TermDeposit/RecurringDeposit_LoanDisbursement.razor`
(Maker) and `RecurringDeposit_LoanDisbursement_View.razor`. Spec: `specs/ecs-extension/17-rd-loan-disbursement.md`. Data setup (account row
component names, scheme 6 → `Loan_Type 4` with the RD-loan ledgers, ROI margin row) is in `specs/ecs-extension/17-rd-loan-disbursement.sql`;
run it on each ECS database first.

- **Flow.** `GET api/rdloan/Setup/{memId}` (`RdLoanController`, ECS-gated) → `EcsRdLoanHandler.GetSetupAsync`, which reuses
  `EcsRdReceiptRepository.GetEligibleRdsAsync`. Initiate stages `DtoEcsRdLoan` with `Payment_Amount` = loan amount. Approval:
  `SaveTransaction` `case 14` → `BuildPostingAsync` (recomputes, refuses on any change), then `EcsRdLoanRepository.AddLoanAsync`
  (loan_master / disb / roi / lien / lien_trn, own MAX+1 allocator) and `MarkLienAsync` (`LienMarked`), flushed at once with
  `CompleteAsync` so later shared adders in the voucher don't collide. The `loan_trn` `I` row goes through `SaveTransaction`'s
  `loanTrnList`. `TransactionsHandler` now injects `IEcsRdLoanHandler` too. One acc 14 line per voucher.
- **Rules** are in `Utility/EcsRdLoanCalculator.cs` (pure, shared): borrowing power = Σ received × `Elig_Per` (`TD_Type 2`) / 100, rounded
  once to a rupee; ROI = highest RD rate + `loan_roi_template` margin; due date = latest maturity; lien share pro-rata to drawing power,
  last RD takes the remainder.
- The scheme is the branch's single live `Loan_Type 4` scheme — deliberately not type 1, so the loan stays out of salary demand.
- **Blocks:** liened RD (one open loan per RD), a pending acc 2 / 10 / 14 line, an unrecovered demand, nothing received. A pending acc 14
  line also blocks an RD refund (`EcsRdRefundHandler`); it does **not** block RD receipts — the approval recheck catches a changed
  received amount instead.

### ECS RD loan receipt (acc 25, "Recurring Deposit Loan Receipt")

A Member Transaction **receipt** component that repays loans on RD (acc 14): `Components/TermDeposit/RecurringDeposit_LoanReceipt.razor`
(Maker) and `RecurringDeposit_LoanReceipt_View.razor`. Spec: `specs/ecs-extension/18-rd-loan-receipt.md`. The account row's component
names come from `specs/ecs-extension/18-rd-loan-receipt.sql`; run it on each ECS database.

- **Flow.** `GET api/rdloanreceipt/Loans/{memId}` (`RdLoanReceiptController`, ECS-gated) → `EcsRdLoanReceiptHandler.GetLoansAsync`, which
  reuses `EcsLoanRecoveryRepository`'s loan_trn / loan_roi reads and `EcsRdLoanRepository.GetRdLoanSchemesAsync`. Initiate stages
  `DtoEcsRdLoanReceipt` with `Receipt_Amount` = total received. Approval: `SaveTransaction` `case 25` → `BuildPostingAsync` (recomputes,
  refuses on any change), then `EcsRdLoanReceiptRepository.CloseLoanAsync` for each fully repaid loan (loan, lien, lien_trn, `LienMarked`)
  without saving. The `R` rows and voucher lines go through `SaveTransaction`'s `loanTrnList` / `finVoucherTrns`. `TransactionsHandler`
  now injects `IEcsRdLoanReceiptHandler` too. One acc 25 line per voucher.
- **Interest** is `EcsInterestCalculator` (int_application 2, no penal) from the last `IntCalc_Date` to min(business day, `Last_DueDate`);
  `IntCalc_Date` is stamped with that end date, so nothing accrues after the cap.
- **Rules** are in `Utility/EcsRdLoanReceiptAppropriator.cs` (pure, shared): interest of every loan, then principal, oldest first; manual
  split in whole rupees with interest first enforced; closure = both balances reach 0. A loan in another pending acc 25 line is locked.

### ECS demand calculation (spec 12)

Page `Pages/ECSLoan/ECSDemandCalculation.razor` (`/ecs-demand-calculation`, Admin), API `api/ecsdemand/*`
(`EcsDemandController`, ECS-gated server-side), `EcsDemandHandler`, `EcsDemandRepository`. Spec:
`specs/ecs-extension/12-ecs-demand-calculation.md` (§14 decisions, §15 departures).

- **Rules are in `BusinessLogic/Concrete/EcsDemandCalculator.cs`**, pure and DB-free like `EcsInterestCalculator`,
  which it calls for interest/penal current. Ledger sums count valid rows dated **before** the due date.
- **Preliminary demand** (the page's save, optional, due date in the next month) writes `mem_demand_master` / `mem_demand` /
  `mem_demand_status`, plus salary-list copies on daily-interest branches. It posts no ledger rows and can be deleted.
- **Posting happens only in month-end Day End.** `PostAsync`, `DeletePostedAsync` and the expired-member delete/revoke always
  return `PostingRule` ("Month-end Day End posts demand…"). `CalendarHandler` step 7 calls `CalculateForDayEndAsync`, which posts
  only on the last working day of the month (`IsLastBusinessDayOfMonthAsync`, holidays skipped). It runs inside Day End's
  transaction and branch lock, so it must not open its own transaction. A failure rolls back the whole Day End.
  - It retires the preliminary demand, recalculates, saves a new master / lines / office statuses, posts, and sets `IsDemandUpdated`.
  - Rows are dated on the **due date**, in the due date's financial year, with the zero voucher id: `loan_trn` `D` (`IntCalc_Date`
    always stamped), `deposit_trn` `D`, `termdeposit_trn`, and `mem_trn` `D` (sundry debtors, `Demand_Amt` only). Only current
    amounts are posted, never arrears.
  - **Sundry lines come only from the preliminary demand** (`carried`). With none saved, the final demand has no `S` lines and
    `mem_trn` gets no rows.
  - Two paths, chosen by `AutomaticAsync` (the branch's daily-interest cutover, spec 41a). Enabled: `FinaliseAsync` in
    `EcsFinalDemand.cs`, where the `loan_trn` `D` row carries zero interest and penal because daily interest already recorded them.
    Not enabled: the rest of `CalculateForDayEndAsync`, where the `D` row carries them; an already posted demand is skipped.
- **Guards:** previous demand posted and its recovery saved for every office, one live demand per due date, token business
  day = open day, ECS branch.
- **Stop Demand** (`Pages/ECSLoan/ECSStopDemand.razor`, `/ecs-stop-demand`, Admin) maintains `mem_demand_stop` for a
  due date via `api/ecsdemand/StopList|Stop|Unstop/{id}`. The list is locked once that due date's demand is
  calculated. Legacy data has duplicate active rows per member and date; Unstop clears them all.
- **Delete Demand for Expired Members** (`Pages/ECSLoan/ECSExpiredMemberDemand.razor`, `/ecs-expired-demand`, Admin)
  ports TSIS `frmLoanDemandDeleteForExpiredMembers`. It is now **view-only**: it lists an expired member's loan rows, but
  `api/ecsdemand/ExpiredDelete/{trnId}` and `ExpiredRevoke/{trnId}` always refuse.
- **Menu:** unlike the other ECS pages these have nav entries — `specs/ecs-extension/12-ecs-demand-calculation.sql`
  points the "Demand Calculation", "Stop Demand" and "Delete Demand for Expired Members" placeholders under "Thrift
  Society Demand" (Admin) at the three pages. Per branch, ECS only, idempotent; run it on each database.
- The demand entities had wrong column names and `int` ids that overflow; they are fixed. `Deposit_Options.Voc_Id`
  has no column and `Deposit_Roi_Templates.Usr_Id/Yr_Id` overflow `int`: project those tables, don't load them whole.

### ECS recovery appropriation (spec 13)

Page `Pages/RecoveryAppropriation/RecoveryAppropriation.razor` (`/recovery-appropriation`, Admin/Maker/Checker; the existing menu row
already points at it), API `api/ecsrecovery/*` (`EcsRecoveryController`, ECS-gated), `EcsRecoveryHandler`,
`EcsRecoveryRepository`. Spec: `specs/ecs-extension/13-ecs-recovery-appropriation.md`.

- **Per pay office** (`mem_demand_status`): appropriate (Maker) → save (Checker; receipts + one voucher) → delete saved → delete
  appropriation. Members belong to an office by their **current** `mem_master.office_id`.
- **Rules are in `BusinessLogic/Concrete/EcsDemandAppropriator.cs`** (pure): `Revise` writes the revised demand into the
  `*2` columns; `Appropriate` splits in `mem_collection_priority` order and creates `A` (advance on a loan not in the
  demand) and `B` (excess, `creditor_*`) lines. The migrated data calls TSIS's `P` lines `A` — keep `A`.
- `Mem_CollectionPriority` maps to `mem_collection_priority` (fixed `[Table]`; `priorityled_id` is a 12-digit id).
- Spec 12 refuses to calculate the next demand until every office's recovery is saved, so an unsaved office also fails the
  month-end Day End. A posted demand cannot be deleted.
- **Spec 13a** (`specs/ecs-extension/13a-ecs-recovery-appropriation-modifications.md`, §10 decisions): the Maker downloads
  a specimen sheet of the office's members (`api/ecsrecovery/Specimen/{demandId}/{officeId}?format=xlsx|csv`,
  `EcsRecoverySheetWriter`, no package), sends it to the pay office, uploads what comes back
  (`api/ecsrecovery/Upload/{demandId}/{officeId}`, `.xlsx`/`.xls`/`.csv` via ExcelDataReader in `EcsRecoverySheetReader`;
  a blank amount = nothing recovered) and appropriates; a Checker saves or rejects (`api/ecsrecovery/Reject`). Roles are
  enforced per action on the server; the appropriating user cannot save or reject unless Admin. The revised demand is
  recalculated **as on the recovery date** for every head (loan interest/penal with fresh accrual, deposits, RD). Ledger rows
  are dated on the due date (loans: not before their last transaction), the voucher on the business day; loan `R` rows stamp
  `IntCalc_*` / `PICalc_*`. Needs `specs/ecs-extension/13a-ecs-recovery-appropriation.sql` (new `mem_demand_status` columns)
  run on **every** database first, or every `mem_demand_status` query fails.
- **Office list** hides offices whose recovery is saved (and so the last fully saved demand) unless *Show saved offices* is
  on — the switch is the way back to Delete saved. A search box filters by office name. Filtering is in the page only.
- **Recovery Refund** (`Pages/RecoveryAppropriation/RecoveryRefund.razor`, `/ecs-recovery-refund`, `api/ecsrecovery/Refund`)
  moves part of a member's saved receipts to the excess ledger by editing the recovery voucher **in place** (spec 13 §16),
  so deleting the saved recovery reverses refunds too. Admin/Checker. Its menu row comes from `12-ecs-demand-calculation.sql`.

### ECS loan sanction rules (spec 43)

Spec: `specs/ecs-extension/43-ecs-loan-sanction-modifications.md`. Run its `.sql` on each ECS database before deploying the code.

- **Dormant** (`memberstatus = 2`) borrowers are refused at member load, scheme selection and save. The check is not in
  `GetMemberByIdAsync`, which also opens old sanctions. A dormant member may still be a surety.
- **Rates** come only from `loan_roi_template`. `SaveCoreAsync` rereads them and refuses a difference; the page's boxes are display only.
- **One surety, one member.** `GetSuretyUsesAsync` = live `loan_type 1` loans plus pending (`E`) sanctions of *other* members, for
  schemes with `IssurityMemberRequired = 1`. Registration alone is not "in use". The blank id (branch code + `0000000`) is never a surety.
- **Manual recoverables** come from `loan_sanction_deductions` (`M` borrower / `S` surety), maintained at
  `/ecs-loan-sanction-deductions` (`api/ecssanctiondeductions`, Admin saves). On save the server takes the ledger and `Mem_Id` from
  the `Deduction_Id`. Share capital still goes through the `MS` / `SS` choice, never a manual row.
- **Checks:** `43-ecs-loan-sanction-checks.cs` writes to its database; use a disposable `*_test` copy.

### ECS onboarding (spec 37)

The gate (§4, departures in §4.5) and steps 1–2 (Setup and Ledger openings, departures in §15.5) are built. Workbooks 3–6, the
tally R1–R13, Verify, the declaration and the commit are not, so **nothing is written to live tables** yet.

- **Flag:** `gen_bank_name.is_onboarding_complete`, default true (`specs/ecs-extension/37-onboarding.sql`). It is deliberately
  **not mapped** on `Gen_Bank_Name`. `OnboardingRepository` reads it with raw SQL, and a missing column, no row or a null mean
  complete. So the code is safe before the DDL runs. Don't add the property to the entity until every database has the column.
- **Server gate:** in `Program.cs`, right after the must-change-password block. It reads the flag live, and only for paths
  `OnboardingGateAllows` refuses. A refused API call gets 403 with a JSON `Message`; a refused page redirects to `/onboarding`. A new
  endpoint a gated society needs (the wizard's uploads, say) must sit under `/api/onboarding` or it is blocked.
- **Client:** `api/Auth/me` → `UserInfoDto.IsOnboardingComplete` → the `OnboardingComplete` claim. `Login.razor` routes there, and
  `MainLayout` hides `NavMenu`. The page is `Pages/Onboarding/OnboardingWizard.razor` (`/onboarding`) on `OnboardingLayout` (no nav);
  its status comes from `api/onboarding/Status`.
- To gate a branch by hand: `update gen_bank_name set is_onboarding_complete = false where brcode = '<BrCode>';`.
- **Workbooks.** `api/onboarding/Session` (creates the session on the Admin's first visit; C = start of the claims' financial
  year), `Template/{SETUP|LEDGERS}`, `Upload/{workbook}` (`.xlsx`, ≤ 10 MB), `MyUpload/{workbook}`, `Issues`, `Report`.
  Writes are Admin-only and refused unless the branch is ECS and onboarding is incomplete (`OnboardingHandler`). The Setup
  template is pre-filled from `appsettings` `Onboarding:TemplateBrCode` (default `11005`).
- **Staging tables** `onb_session` / `onb_upload` / `onb_row` / `onb_issue` / `onb_audit` come from `37-onboarding.sql`; a
  database without them shows a message on the page instead of failing. Cells are staged as raw strings and the whole
  session is re-validated after every upload.
- **Rules are pure** in `BusinessLogic/Onboarding/` (`OnboardingSchema` is the single source for sheets and columns; reader,
  value parser, validator, template and report writers, template defaults), so they can be checked with a script and no
  app. New workbooks go into `OnboardingSchema.Workbooks` and the handler's `Steps`.

## Lockers

**Locker Master** (`Pages/Lockers/LockerMaster.razor`, `/locker-master`, Admin; menu row 11005015 from
`specs/lockers/01-locker-master.sql`) maintains `lockers` and `locker_size_master` for the claims' branch through
`api/lockermaster/*` (`LockerMasterController` → `LockersHandler` / `LockerSizeMasterHandler`). Spec:
`specs/lockers/01-locker-master.md`.

- `locker_status_master` is **global** (no `BrCode`) and read-only here; code depends on the literals in
  `Utility/LockerStatuses.cs`. Allotment lists only `Vacant` lockers with no `Active` allotment and no pending acc 55
  line, and approving acc 55 sets `Allotted`.
- A locker is **in use** with an `Active` `locker_allotments` row or a pending (I/M) acc 55 staging line (its JSON's
  `LockerId`). In use, it cannot be changed. It can be deleted only if it was never allotted, because `lockers` has
  no soft-delete column. Sizes are never deleted; `Is_Active` retires them.
- Ids are `brCode` + a 7-digit running number per branch (`Repository/Concrete/BranchSequence.cs`), under a table
  lock. A size's `Rent_Amount` is read live by rent receipts of existing allotments.

**Locker Closure** (acc 57, Member Transaction component `Components/Locker/LockerClosure.razor`, no view component)
refunds the deposit TD with interest, recovers rent due and frees the locker. Spec: `specs/lockers/02-locker-closure.md`.

- **Flow.** `GET api/Locker/ClosureBalances/{memId}` (branch and date from claims) → `LockerClosuresHandler`. Approval:
  `BuildAccountEntriesAsync` `case 57` → `LockerClosuresHandler.BuildPostingAsync`, which recomputes and refuses on any change,
  then closes the TD (trn row through the shared TD list), sets the allotment `Closed`, adds `locker_closures` and a rent row
  without saving, and sets the locker `Vacant`. `TransactionsHandler` now injects `ILockerClosuresHandler` too.
- **Rules** are in `Utility/LockerClosureCalculator.cs` (pure, shared): interest = refund × TD ROI × days / 36500 rounded once;
  net = refund + interest payable − rent due; on a cash voucher rent is met by adjustment from interest, then deposit.
- **Locks:** a pending acc 57 or acc 56 line of the allotment blocks a closure; `case 56` refuses a non-`Active` allotment.
  The original `UNIQUE (customer_id, locker_id, status)` allows one closed row per member and locker;
  `specs/lockers/04-locker-reclosure.sql` replaces it with one `Active` allotment per locker (applied to `ecs_test` only).
  The preview blocks a second closure only while the old key exists (`OneClosedAllotmentRuleAppliesAsync`), and
  `case 55` refuses a locker that already has an `Active` allotment.

**Locker scheme and ledgers.** `case 55` opens the deposit under the branch's own type `L` scheme
(`TermDepositSchemeRepository.GetLockerDepositSchemeAsync`), else the shared 60001 that PCARDB uses for every branch.
`specs/lockers/03-ecs-locker-setup.sql` (idempotent, every ECS branch) adds the LOCKER DEPOSIT, INTEREST PAID ON LOCKER
DEPOSIT and LOCKER RENT RECEIVED ledgers, the scheme (60001 for 11005, 14290060001 for 1429) and a valid
`locker_settings` rent ledger. Applied to `ecs_test` only; run it on `ECS` / `ecs_test2` **after** this code is
deployed, or older code posts 1429 deposits to 11005's scheme. Spec: `specs/lockers/03-ecs-locker-setup.md`.

## Gotchas

- **`Infin8.Coapp.API` is not in the solution** and is not built. It is a stale parallel host: `net9.0`,
  EF Core **SQL Server** 8.0.11, packages from .NET 8, one commit ever. `specs/02` says to register
  services in both `Program.cs` files — that advice is obsolete. **Only `Infin8.Coapp.UI/Program.cs`
  matters.** Its DI list has 101 active registrations vs the API's 42.
- **`Utility/JwtService.cs` and `Utility/RoleConstants.cs` never compile** — they are `<Compile Remove>`d
  in `Infin8.Coapp.Utility.csproj`. The live copies are in `Infin8.Coapp.Repository/` (declared in
  namespace `Infin8.Coapp.Utility`, which is why the illusion holds). Editing the Utility copies does
  nothing.
- **`Infin8.Coapp.Logger` is an empty project** — no `.cs` files, referenced by nothing. There is no
  logging abstraction in this solution; handlers rethrow as `InvalidOperationException` or write to
  `Console`.
- **`Utility/DtoToModel.cs` is an empty stub.** Entity construction goes through
  `Utility/GetModalObject.cs` — static factories with very long *positional* parameter lists (one takes
  ~90). Trailing unlabelled `0, 0, 0` arguments are the most error-prone construct in the codebase;
  count carefully.
- `Repository.cs` base class is inconsistent: `DeleteAsync` and `EditAsync` call `SaveChangesAsync`
  themselves, breaking the unit-of-work boundary. `Add`/`Edit`/`Delete` do not.
- The `Task<bool>` write convention is largely meaningless — the common handler template overwrites the
  repository's result with `result = true` before returning.
- `AppState` is registered `AddSingleton` on the server. Nothing injects it (the only `@inject AppState`
  is commented out), but do not start — a singleton holding `UserId`/`BrCode` leaks across users.
  `TransactionStateService` *is* a server singleton that ~20 components subscribe to.
- `mem_master` is the one entity with an all-lowercase class name and all-lowercase properties
  (`mem_id`, `memberno`, `brcode`). Member queries read `x.mem_id`, not `x.Mem_Id`.
- The 34 controllers in `Infin8.Coapp.UI/Controllers/` are declared in namespace
  `Infin8.Coapp.API.Controllers` — they were copy-pasted from the dead API project. Don't let the
  namespace fool you into editing the wrong file.
- Browser page authentication challenges redirect to `/login?returnUrl=...` through
  `UI/Authentication/BrowserAuthentication.cs`; APIs retain 401 for token refresh. Static SSR rejects
  unauthorized requests before `Routes.razor` can run, so its `RedirectToLogin` component alone is not
  sufficient. Login validates the session and returns only to a local URL with a full page load.
- `NavMenu.razor` is the single component that injects a handler directly (`IMenuMainHandler`) and the
  only one running `@rendermode InteractiveServer` — the sidebar lives on a SignalR circuit while page
  bodies run in WASM. Do not treat it as a template for new pages.
- Several components have abandoned variants still in the build (`*_old`, `*_Renewal2/3`, `*ChatGpt`,
  `*_GPT`), and there are three overlapping modal implementations plus two autocompletes. Check which
  variant is actually routed before editing.

## Reports

RDLC via `ReportViewerCore.NETCore`, PDF only (`LocalReport.Render("PDF")`); the Excel/Word calls are
commented out.

**PDF rendering works only on a Windows host.** On macOS/Linux, `Render("PDF")` throws
`PlatformNotSupportedException`: `System.Drawing.Common` is Windows-only from .NET 7 on, and the
renderer also needs Uniscribe. Installing `libgdiplus` does not fix it. `MicrosoftReport.CreateLocalReport`
catches the exception, writes it to the console and returns an **empty byte array**, so on a Mac dev
machine every report endpoint returns `200` with no bytes and the page shows a blank or "empty" report.
Don't debug the RDLC for that symptom on a Mac. To check field binding on a Mac anyway, render to `"CSV"` instead of `"PDF"`: the CSV
renderer needs no GDI, and an unbound field comes out as an empty column (binding is **case-sensitive** —
`memberNo` does not bind `MemberNo`, a common fault in reports copied from TSIS). When a document must render on any host, draw it as HTML
from a data endpoint instead; the ECS Office Note does this (`api/loansanction/OfficeNoteData`, printed
with `printElement` in `UI.Client/wwwroot/js/pdfViewer.js`). Definitions live in `Infin8.Coapp.UI/Reports/*.rdlc` and are resolved at runtime as
`{ContentRootPath}/Reports/{ReportFileName}`.

Every controller builds that path with `Path.Combine(ContentRootPath, "Reports", ReportFileName)`. Older code
used `$"{ContentRootPath}\\Reports\\"` with Windows backslashes, which throws `FileNotFoundException` on a Mac
before the renderer is reached; don't reintroduce it.

About 40 `reports_master` rows came over in the Access migration from the old TSIS WinForms system and have
**no ECS code behind them** — no controller builds their dataset. Their `.rdlc` files were copied unchanged
from TSIS (e.g. `LoanLedger.rdlc`, `Demand_Vertical.rdlc`, the `Dividend*` and `IT*` reports), so they will not
render until someone writes the controller and dataset; most ECS reports were adapted from their TSIS
originals, so expect to edit the `.rdlc` too (its `<DataSet Name>` must match the C# side). Seven files exist
nowhere and are still missing: five Crystal `.rpt` files (`DepositFWDFWS`, `JLMemberWiseOutstanding`,
`JLMembewiseOutstanding`, `JLVerificationStatement_ornaments`, `MembersDividendIntOnTDPendingList`),
`PersonalRegisterSociety.rdlc` (report 85 prints without it; see below) and `RecurringDepositRegister_New.rdlc`.

Report pages pick a report by `Report_Id` in a hard-coded `switch`, not by name, and load their dropdown by
`ReportGrp_Id`. Report pages are linked as `menu_sub` rows under the "Reports" menu, with `form_name` = the route.
The four pages added for the TSIS port — `/reports-certificate` (group 15), `/reports-income-tax` (group 14),
`/reports-personal-register` (group 11) and `/utility-emi-schedule` (report 126) — get their rows from
`specs/reports/02-report-menu-rows.sql` (per branch, idempotent); run it on each database.

**Personal Register to Members** (report 84, `/reports-personal-register`) has its own export:
`PersonalRegisterExport` prints a per-member A4 statement (summary of accounts, month-wise receipts and payments,
account ledgers), and the Excel is a flat ledger. The rules are in the pure `PersonalRegisterBuilder`; spec
`specs/reports/06-personal-register-members.md`. The RDLC print is unchanged. `ReportsHandler.GetMemberReport` reads
**only group 1**. Look up a report in another group with `GetGroupReport(groupId, reportId, branch)`, or it comes back
null. Branch 1429 has no group-11 rows, so it resolves report 84 through the 11005 catalogue fallback in
`EnabledReportDefinitions`.

**Personal Register for Society** (report 85, same page and action) is the office copy: the same statement on A4
landscape, plus the loan position as on the to-date of the member, the surety and the members who name this member as
surety (`PersonalRegisterBuilder.AddLoanPositions`), with penal in columns of its own. It has PDF and Excel only. The
page hides **Print (RDLC)** for it, and the action returns 400 without `export`. Spec
`specs/reports/07-personal-register-society.md`.

Reports are **discovered from the `Reports_Master` database table**, not the filesystem — adding a
report requires a DB row, not just a file. The `.rdlc` `<DataSet Name="...">` must match the dataset
name string passed in C#. `report_id` is the table's primary key, so the catalogue exists once per database:
an ECS branch with no rows of its own in a report group uses branch `11005`'s rows for that group
(`ReportsRepository.EnabledReportDefinitions`, every group). `GetReportNameList` returns an empty list, not 404.

Member Register (report 11) takes a Member No range (`api/ReportsMember/GetMemberRegister?fromMemNo=&toMemNo=`,
at most 500 members) and prints one member per page. Print PDF / Download Excel draw it in
`ReportServices/Exports/MemberRegisterExport.cs` (photo, Aadhaar masked to the last four digits, ₹10 a share via
`ShareFaceValue`); Print (RDLC) still uses `MemberRegister.rdlc`.

Members Cancellation (9), Members List (10) and Members Voters List (121) print PDF / Excel through
`MemberCancellationExport`, `MemberListExport` and `MemberVotersListExport`, all built on the shared `MemberRegister`
page model (`Layout.Landscape` gives A4 landscape; `Note: null` drops "Amounts in Rupees"). Their RDLC prints are
unchanged. Cancellation reads every line of the vouchers with a `DP` line (`GetMemberCancellationVouchersAsync`). The
cash ledger, `Map_Banks` ledgers and `GB` (member suspense creditor) receipts are the *settling* lines; the others are
particulars, and net = payments − recoveries. Most ECS cancellations credit the net to SUNDRY CR GENERAL, and the RDLC
lists that as a receipt, so it prints net 0. The voters list joins one grouped `mem_trn` balance query. Don't go back to
a per-member correlated subquery: `mem_trn` has no index on `mem_id`, and that took 4.4 s on 1,991 members.

`ReportViewer/` at the repo root is an untracked local copy of the ReportViewerCore *source*, for
reference only — it has its own solution and nothing in the build depends on it. The dependency is the
NuGet package.

`Infin8.Coapp.UI.csproj` marks `Reports/**/*.rdlc` `CopyToPublishDirectory`, so `dotnet publish` ships them
in `Reports/` next to the app (ContentRootPath). They are not copied to `bin/` — in dev, ContentRootPath is
the project folder. A new report must be an `.rdlc` under `Reports/` to be published.

## Conventions

Namespaces `Infin8.Coapp.<Layer>`. Handler + interface + repository + interface + UnitOfWork wiring for
every new data path. Commit messages are plain-English feature status (`"X commenced"` / `"X completed"`).

**There is no global render mode** — `App.razor` and `Routes.razor` are static SSR, so every
interactive component must declare its own `@rendermode`. A page that omits it silently renders
static and will not respond to events (six routable pages currently have this bug).

**No third-party Blazor UI library** (no MudBlazor/Radzen/Syncfusion/Telerik). Styling is hand-written
Bootstrap 5.3 with Bootstrap Icons; JS interop lives in `UI.Client/wwwroot/js/`. Bootstrap's JS and
the icon font are loaded from CDN at versions that don't match the local/libman pins.

# 36 — ECS Deposit Interest (FD and RD): due-date calculation at Day End, month-end provision, approval recheck

> Status: **Draft** for review. Nothing here is implemented. Replaces the manual TSIS screen `frmTDFDInterestCalculation`
> ("Create / View / Delete Interest on FD") and fills Day End steps 5–6 for ECS branches. §14 lists the decisions
> proposed, §15 the points the reviewer must settle, §13 the TSIS behaviours not carried over. Text in *italics*
> describes TSIS. Related specs: `12-ecs-demand-calculation.md` (the Day End step 7 hook copied here),
> `14-rs-receipt-component.md`, `15-rd-new-account.md`, `16-rd-refund.md`.

## 1. Purpose

Two different things are both called "interest calculation". This spec keeps them apart:

| | What it is | When | Where it lands |
|---|---|---|---|
| **Interest due** | the interest for each completed payout period of a periodic FD, and what is left at maturity of any FD | on the due date | a `termdeposit_trn` row, no voucher (memo for the FD ledger and for payment) |
| **Interest incurred, not yet paid** | interest due but unpaid, plus interest accrued for broken periods, cumulative FDs and RDs | last business day of every month | one journal voucher: Interest Paid on FD / RD ↔ Interest Payable |

Goals:

- Nobody has to remember to run anything. Both steps run inside Day End.
- A payment is never wrong because a batch did not run. Every path uses one calculator that computes only what lies
  after the last applied date (§3).
- The books show interest incurred at every month end and on 31 March, which today they do not (§2.4).

## 2. What exists today

### 2.1 Day End step 5 (FD)

`CalendarHandler.DayEndProcess` step 5 (`BusinessLogic/Concrete/CalendarHandler.cs:139-157`) calls
`GetFDIdListForDayEndCalculation` and then `GetFDPayableByTDIdsAsync(…, accountId 7)`, and adds one `termdeposit_trn` row
per FD. Problems:

| # | Problem | Where |
|---|---|---|
| 1 | FDs are selected by `ValueDate.Day == processDate.Day`. Day Begin opens only `N` days (`CalendarRepository.DayBeginProcess`), so Day End never runs on a holiday. A due date on a holiday, or on the 29th–31st in a shorter month, is put off until the next business day with the same day of the month. The catch-up loop in `GetFDPayableByTDIdsAsync` then pays the missed periods, so the amount is late, not lost. Example: §5.6 A. | `Repository/Concrete/TermDepositTrnRepository.cs:149` |
| 2 | `TDScheme_Id < 11001400` is a cut-off for one branch. TVS (1429) scheme ids are `1429003xxxx` and never pass. At branch 11005 the ids are 30001–40001 and all pass, so its RD (40001) and Security Deposit (30005) go through the FD rules. | `TermDepositTrnRepository.cs:150` |
| 3 | A row is written for every FD selected, even when the interest is 0. For `InterestPayableFrequency = 0` the row's `InterestAppliedDate` is the **maturity date** even before maturity. | `BusinessLogic/Concrete/TermDepositTrnHandler.cs:137` |
| 4 | Rows carry `Voc_Id = 0` and no voucher is posted. | `CalendarHandler.cs:147` |

Step 6 (RD) is an empty region.

### 2.2 Transaction time (acc 7 interest payment, 8 refund, 9 renewal)

`FixedDeposit_Payment.razor:747` calls `api/TermDeposit/GetFDPayable`. That calculates from
`Max(InterestAppliedDate)` (or the value date) to the transaction date, so it catches up whatever Day End missed. The
result is staged as JSON. On approval, `TransactionsHandler.SaveTransaction` cases 7, 8 and 9
(`TransactionsHandler.cs:256-544`) post the **staged** figures without recomputing them. Nothing stops the same FD from
sitting in two pending lines. Cases 7 and 8 take their ledgers from `map_general` (`FD_Int_Led_Id`, `FD_Led_Id`), and at
TVS both are 0 in `ecs_test`. Case 9 takes the scheme's ledgers.

### 2.3 TSIS

*TSIS has a manual screen, `frmTDFDInterestCalculation`, with Create, View and Delete. Create runs
`GetFDPayableItems(…, 7)` for every FD as on a chosen date. It writes rows only for interest > 0, dated the day before,
and links them to a `TermDeposit_IntCalc_Calender` row through `tdcalc_id`. With "monthly basis" set
(`IsFDIntCalcOnMonthBasis`), the next run date is the last one plus a month. Delete soft-deletes the run's rows unless a
later transaction exists. No voucher is posted.*

### 2.4 The books

Interest reaches the general ledger only when it is paid (Dr Interest Paid on FD, `TransactionsHandler.cs:269`).
Interest that has been incurred but not paid is never posted. Both ECS branches in `ecs_test` have a ledger named
"Interest payable" (`…0129`), but it carries no amounts.

### 2.5 The interest calculation calendar

`TermDeposit_IntCalc_Calendar`, its handler and its repository exist but nothing calls them. The DbSet is named
`TermDeposit_IntCalc_Calender` (`Repository/CSISContext.cs:183`), so EF queries `termdeposit_intcalc_calender`. The
table is actually called `termdeposit_intcalc_calendar` and holds 20 TSIS runs (the last in 2021). Any use of the entity
would fail today. `IsInterestOnFDAlreadyCalculatedAsync` also has no `BrCode` filter.

### 2.6 Data in `ecs_test` (4 Dec 2026)

| Branch | Scheme types (live schemes) | Live deposits |
|---|---|---|
| 1429 (TVS) | F 14290030001/2, C 14290030004, R 14290040001, S 14290030005 | 41 RDs (₹3,31,500 a month in all); no live FD |
| 11005 | F 30001/2, R 40001, S 30005 | none |

239 FDs are closed across the two branches. `map_general.isfdintcalconmonthbasis` is false in both branches.

## 3. Principles

1. **One calculator.** `Utility/EcsDepositInterestCalculator.cs` (§5) is pure and DB-free, like `EcsRdRefundCalculator`.
   Day End, the Maker's figures, the approval recheck, the provision and the read-only page all call it.
2. **Catch-up, never double.** Every call works out only what lies after the deposit's last applied date. Running it
   early (Day End) and again later (a transaction) gives the same total as running it once. So no payment depends on a
   batch having run, and nothing is counted twice.
3. **No manual step.** There is no "Calculate interest" button. The only manual screen is a read-only "as on" schedule
   (§10).
4. **Approval recomputes.** As in every ECS Member Transaction component, the Checker's approval recomputes the figures
   and refuses if anything changed (§8).
5. **PCARDB is untouched.** Everything here sits behind the ECS check (`Gen_Bank_Name.Bank_Type = 3`, the same
   `IsEcsAsync` as `EcsDemandHandler`). PCARDB keeps today's step 5.

## 4. Scope

In scope: ECS branches; scheme types **F** (Fixed Deposit), **C** (Cash Certificate, treated as a cumulative FD; see
§15.2) and **R** (Recurring Deposit).

Out of scope:

- **S** Security Deposit. It has its own calculation (`TermDepositTrnHandler.CalculateSecurityDepositInterest`).
- Thrift and family welfare deposits (`deposit_trn`), which belong to the dividend module.
- Loans, and penal interest on RDs (spec 14).
- Interest after maturity on deposits not yet claimed. None is paid today (§15.3).
- PCARDB branches.

## 5. Calculator — `Utility/EcsDepositInterestCalculator.cs`

The calculator is pure and DB-free, and works in `decimal` internally. Each amount is rounded **once** to a rupee,
`MidpointRounding.AwayFromZero`, and returned as `double` (the same as `EcsRdRefundCalculator.SimpleInterest`).

### 5.1 Input (`DtoEcsDepositInterestInput`, one per deposit)

| Field | Source |
|---|---|
| `TD_Id`, `TD_No`, `Mem_Id`, `TDScheme_Id`, `SchemeType` | `termdeposit_master`, `termdeposit_schemes.tdschemetype` |
| `ValueDate`, `MaturityDate`, `PeriodInMonths`, `PeriodInDays` | master |
| `Amount` (P for an FD, the instalment D for an RD), `RateOfInterest` (R, % a year), `MaturityAmount` | master |
| `InterestPayableFrequency` (f), `IsDiscountRate`, `IsCompoundInterest`, `CompoundFrequency` (c) | master |
| `Calculated` = Σ `InterestCalculatedAmount`, `Paid` = Σ `InterestPaidAmount`, `Received` = Σ `DepositReceiptAmount` | valid `termdeposit_trn` rows (`!TD_Delete`, `Voc_Status = 'V'`, `Trn_Date ≤ asOn`) |
| `LastApplied` = Max `InterestAppliedDate` of those rows, or null | as above |
| `IntLed_Id`, `IntPayableLed_Id` | scheme (§11) |

The repository filters `BrCode` on every alias: master, scheme and trn.

### 5.2 Due dates of a periodic FD

A periodic FD has f ≥ 1 and `PeriodInMonths > 0`. Its due dates are

`due_k = EcsRdReceiptAppropriator.AddMonthsKeepEnd(ValueDate, k × f)`, for k = 1, 2, …

They are always counted **from the value date**, never chained from the previous due date. Chaining drifts: an FD dated
30 Jan would go 28 Feb → 28 Mar instead of 28 Feb → 30 Mar. A month-end value date stays at month end. The last period
always ends on `MaturityDate`.

### 5.3 `Due(input, asOn)`: interest falling due up to a date

Returns a list of (due date, amount):

- **Periodic FD.** One row for each `due_k` with `LastApplied < due_k ≤ asOn` and `due_k < MaturityDate`. The amount is:
  - simple rate: P × R × f / 1200;
  - discount rate: P × R × f / (1200 + R).

  These are the formulas of `UtilityHandler.CalculateInterestForFixedDeposit`.
- **Maturity, for every FD.** If `MaturityDate ≤ asOn` and `LastApplied < MaturityDate`: one row dated `MaturityDate`
  with amount = `MaturityAmount − P − (Calculated + the periodic rows above)`, never below 0. This is today's rule
  (`TermDepositTrnHandler.cs:128,143`).
- **Cumulative (f = 0) and day-period FDs:** only the maturity row.
- **RD:** nothing. RD interest is paid only by the RD refund (spec 16), which works from amounts received, not from
  calculated rows.

### 5.4 `Earned(input, asOn)`: interest earned from the value date to a date

| Deposit | Earned as on `asOn` (`asOn` is capped at the maturity date) |
|---|---|
| Any FD on or after maturity | `MaturityAmount − P` |
| Periodic FD before maturity | `Calculated + Σ Due(asOn) + broken`. `broken` = P × R × days / 36500, where days run from the last due date reached (or the value date) to `asOn`. A discount-rate FD also uses the simple formula for the broken period. |
| Cumulative FD, compound (`CompoundFrequency` c ∈ {1, 3, 6, 12}) | m = `EcsRdRefundCalculator.CompletedMonths(ValueDate, asOn)`; q = ⌊m / c⌋; I₁ = P × ((1 + R × c / 1200)^q − 1); days from `AddMonthsKeepEnd(ValueDate, q × c)` to `asOn`; I₂ = (P + I₁) × R × days / 36500; earned = I₁ + I₂. This matches the quarterly, half-yearly and annual branches of `UtilityHandler.GetFDMaturityAmount` (which switches on `CompoundFrequency`). Its monthly branch (c = 1) compounds only whole years of months; this spec compounds every completed month (§15.9). |
| Cumulative FD, simple (c = 0); or a day-period FD | P × R × days / 36500, from the value date |
| RD, matured and fully paid | `MaturityAmount − Received` |
| RD, otherwise | `EcsRdRefundCalculator.SimpleInterest(D, n, R)`, where n = min(`InstalmentCount(Received, D)`, `CompletedMonths(ValueDate, asOn)`, `PeriodInMonths`). Uses the **contract** rate: no ROI-band lookup and no foreclosure deduction (§14.5). |

For every FD, earned is capped at `MaturityAmount − P`.

### 5.5 `Provision(input, asOn)`

`Provision = max(0, Earned(asOn) − Paid)`. This is interest incurred and not yet paid, for one live deposit.

### 5.6 Worked examples

Calendar: branch 1429 in 2026. Holidays are Sundays and the 2nd and 4th Saturdays.

**A. Periodic FD.** P ₹1,00,000, R 7.2 %, f = 1 (monthly), simple rate, value date 31-01-2026, 12 months, maturity
31-01-2027, maturity amount ₹1,07,200. Each month's interest is 1,00,000 × 7.2 × 1 / 1200 = **₹600**.

| Due date | Day | Today (§2.1, if the scheme passed the cut-off) | This spec: calculated at the Day End of |
|---|---|---|---|
| 28-02-2026 | Sat, 4th → holiday | 31-03-2026, together with March: ₹1,200 | 02-03-2026 (Mon) |
| 31-03-2026 | Tue | 31-03-2026 | 31-03-2026 |
| 30-04-2026 | Thu | 31-07-2026, April to July together: ₹2,400 | 30-04-2026 |
| 31-05-2026 | Sun → holiday | 31-07-2026 | 01-06-2026 (Mon) |
| 30-06-2026 | Tue | 31-07-2026 | 30-06-2026 |

**B. Cumulative FD.** P ₹50,000, R 8 %, compounded quarterly (c = 3), value date 15-11-2025, 24 months.

- As on 31-03-2026: m = 4, q = 1, I₁ = 50,000 × 0.02 = 1,000.00. Days from 15-02-2026 = 44, so
  I₂ = 51,000 × 8 × 44 / 36500 = 491.84. Earned **₹1,492**.
- As on 30-04-2026: m = 5, q = 1, I₁ = 1,000.00. Days = 74, I₂ = 827.18. Earned **₹1,827**.

**C. RD.** D ₹1,000, R 7 %, 36 months, value date 01-04-2025, every instalment paid in its month.

- As on 31-03-2026: 12 instalments received, 11 completed months, so n = 11 and
  1,000 × 11 × 12 × 7 / 2400 = **₹385**.
- As on 30-04-2026: 13 received, 12 completed months, so n = 12 and **₹455**.

**Provision runs.** FD schemes map to (Interest Paid on FD `…068`, Interest Payable `…129`); the RD scheme to (`…069`,
`…129`).

| Run | A | B | C | FD target | RD target | Voucher |
|---|---|---|---|---|---|---|
| 31-03-2026 (first) | earned 1,200, paid 0 → 1,200 | 1,492 | 385 | 2,692 | 385 | Dr 068 2,692; Dr 069 385; Cr 129 3,077 |
| 30-04-2026 | member drew 1,200 on 10-04; April's 600 due → 600 | 1,827 | 455 | 2,427 (held 2,692 → −265) | 455 (held 385 → +70) | Dr 069 70; Dr 129 195; Cr 068 265 |

Check of April's FD expense: 1,200 paid (Dr 068) − 265 (Cr 068) = 935. That equals April's accrual: A's 600 plus B's
1,827 − 1,492 = 335.

## 6. Day End: interest due (ECS step 5)

In `CalendarHandler.DayEndProcess`, step 5 becomes:

```csharp
if (await _ecsDepositInterestHandler.IsEcsAsync(dayProcess.BrCode!))
{
    var msg = await _ecsDepositInterestHandler.RunForDayEndAsync(dayProcess.ProcessDate, dayProcess.Created_By,
                                                                 dayProcess.YrId, dayProcess.BrCode!);
    // msg != null → Console, like step 7; an exception → dayProcess.Message and goto ErrorDayEndProcess
}
else
{
    /* today's step 5, unchanged */
}
```

Step 6 stays empty. RDs have nothing to do daily (§9), and their provision runs inside the same call (§7).

`RunForDayEndAsync(processDate, …)` does the following:

1. **Selection.** The branch's live FDs: scheme type F or C, `!TD_Delete`, `!AccountClosed`, `Voc_Status = 'V'`. There is
   no day-of-month test and no scheme-id cut-off.
2. **Interest due.** For each FD, call `Due(input, processDate)`. Write one `termdeposit_trn` row per due-date row whose
   amount is > 0. Write nothing for an FD with no due rows.

   | Column | Value |
   |---|---|
   | `Trn_Date` | `processDate` (the Day End date) |
   | `InterestCalculatedAmount` | the period's amount |
   | `InterestAppliedDate` | the **due date** (`due_k` or `MaturityDate`) |
   | `TDCalc_Id` | this run's calendar id |
   | `Voc_Id` | the branch zero id (`BranchScopedId.Floor(brCode)`), as spec 12's demand rows |
   | `Usr_Id`, `Yr_Id` | from Day End |
   | all other amounts | 0 / null |

3. **Calendar row.** Write one `termdeposit_intcalc_calendar` row when step 2 wrote at least one row:
   `TDCalc_Date = processDate`, `TDNextCalc_Date = null`, `BrCode`.
4. **Month-end provision** (§7).

Rules for the whole run:

- **Ids.** The handler's own branch-scoped MAX+1 allocator for every table it writes (`BranchScopedId`, like
  `EcsDemandIdAllocator`). `Trn_SlNo` is the TD's current maximum + 1.
- **Transaction.** It runs inside Day End's transaction and opens none of its own. A failure aborts Day End with
  "Deposit interest: …", the same as step 7.
- **Ordering.** It runs before step 9 (staging balance), because the provision voucher is dated the process date.
- **Catch-up is automatic.** An FD whose due dates were never processed (migrated data, or go-live part-way through a
  term) gets every missed period at the first Day End. The rows are dated that day, and each carries its own due date.

## 7. Day End: month-end provision

**When.** Inside `RunForDayEndAsync`, after step 2, if `EcsDemandRepository.IsLastBusinessDayOfMonthAsync(processDate)`.
This happens every month, not only in March.

**Target.** For every live deposit of type F, C or R: `Provision(input, processDate)`. Interest due today has already
been written in step 2, so it is included in `Calculated`.

**Key.** Each deposit is grouped by its scheme's (`IntLed_Id`, `IntPayableLed_Id`).

**Held.** The Σ target of the key's lines in the previous non-deleted provision run. It is 0 if there is no previous run.

**Delta.** For each key, `Σ target − held`. The deltas are netted per ledger into the voucher lines:

- a positive delta: Dr `IntLed_Id`, Cr `IntPayableLed_Id`;
- a negative delta: the reverse.

**Voucher.** One adjustment voucher dated `processDate`, with the `Yr_Id` of the Day End. It is built like
`EcsRecoveryHandler`'s:

- numbers from `GetNextVoucherSlNosAsync`, `VR/…-AR/…`;
- `Voc_Type` 2, `Voc_Trn_Type` 2;
- `Voc_Pmt` = debit, `Voc_Rpt` = credit;
- `Mem_Id` = the zero id;
- narration "Interest payable on deposits as on dd-MM-yyyy".

When every delta is 0, no voucher is posted, but the run is still saved so that next month's held amount is right.

**Saved.**

- `td_int_provision`: one row with the date, the voucher id (or the zero id), the total target and the total delta.
- `td_int_provision_line`: one row per deposit whose target is > 0, with earned, paid, target and the two ledgers.

**Rules.**

- **Closed deposits drop out.** Their target becomes 0, so the next run releases what was held for them. The interest
  paid at closure was debited to `IntLed_Id`, and this release takes back the part provided earlier.
- **Year end.** On the last business day of March, a deposit whose scheme has `IntLed_Id = 0` or `IntPayableLed_Id = 0`
  aborts Day End: "Set the interest payable ledger of scheme {name} before Day End". In other months such deposits are
  skipped, and a warning goes to the Day End message and to the page (§10).
- **Re-run.** If a non-deleted run already exists for the date, the step is skipped.
- **First run.** Held is 0. The SQL check (§11) confirms that every mapped Interest Payable ledger has a nil balance
  first (§15.1).

## 8. Transaction time for ECS (acc 7, 8, 9)

The Maker screen (`FixedDeposit_Payment.razor`) is unchanged. Only the server changes, and only for ECS branches.

1. **Figures.** In `TermDepositTrnHandler.GetFDPayableByTDIdsAsync`, for an ECS branch, `FDIntCalculatedNow` is
   Σ `Due(input, toDate)` and `FDIntCalculatedDateNow` is the last due date in that list (or `LastApplied` when the list
   is empty). This applies to accountId 7 and 9, and to 8 on or after maturity. A premature refund (accountId 8 before
   maturity) keeps today's rule: band ROI less the TD_Type 3 foreclosure rate.
2. **Approval recheck.** In `SaveTransaction` cases 7, 8 and 9, an ECS branch recomputes every staged FD as on the staged
   `Transaction_Date`. It throws `EcsRecoveryException`, so the message reaches the Checker, when:
   - `Transaction_Date` is not the token's business day;
   - the FD is now closed;
   - any of `Current_Interest_Calculated`, `Current_Interest_Applied_Date`, `Deposit_Refund` or `Total_Interest_Payable`
     differs (tolerance 0.005): "Interest on FD No {no} changed since the line was initiated. Reject it and initiate it
     again."
3. **Lock.** An FD that is in a pending (I/M) acc 7, 8 or 9 staging line cannot be chosen in another line. The approving
   line excludes itself. This is the acc 58 pattern: deserialise the staged JSON to find the `FD_Id`s.
4. **Ledgers.** For ECS, cases 7 and 8 take the FD's scheme ledgers (`Led_Id`, `IntLed_Id`), as case 9 already does.
   `map_general.FD_Excess_IntPaid_Id` stays as it is (§15.6).

## 9. RD

- There is no daily step, and step 6 stays empty. RD interest is paid only by the RD refund (spec 16, acc 10), which
  works from amounts received. Calculated rows for an RD would be ignored there and would only mislead, so none are
  written.
- The month-end provision includes RDs (§5.4). An RD closed by refund drops out of the next run (§7).
- RD receipt, penal, RD loans and the RD refund are unchanged.

## 10. Page — Deposit Interest (read-only)

| Item | Value |
|---|---|
| Page | `Pages/TermDeposit/ECSDepositInterest.razor`, `/ecs-deposit-interest`, roles Admin and Checker, whole-page ECS gate with the `isReady` guard (`ECSLoanSanction.razor` pattern) |
| API | `api/ecsdepositinterest/Schedule?asOn=`, `Runs`, `Run/{provId}`, `CalcRun/{tdCalcId}`. `EcsDepositInterestController`, ECS-gated on the server |

The page has three sections:

1. **As on.** A date no later than the business day (defaulting to it). One row per live deposit: TD No, member, scheme,
   value date, maturity date, rate, earned, paid and payable (= `Provision`), with totals per scheme and per ledger. It
   writes nothing. Printed with `printElement`.
2. **Runs.** Provision runs (date, voucher number, target, delta), each opening its stored lines. Interest-due runs
   (calendar rows), each opening its `termdeposit_trn` rows.
3. **Reconciliation.** For each Interest Payable ledger, the GL balance as on the last run date beside that run's
   target. They differ only if someone posted to the ledger by hand.

There is no Calculate button and no Delete button (§14.6).

## 11. Data changes

**Entities** (attribute-only, no navigation properties):

- `TermDeposit_Schemes`: add `public decimal IntPayableLed_Id { get; set; }`.
- `TermDeposit_IntCalc_Calendar`: add `[Table("termdeposit_intcalc_calendar")]`. This fixes §2.5; the DbSet name can stay.
- New `Td_Int_Provision`: `[Key] decimal Prov_Id`, `DateTime Prov_Date`, `decimal Voc_Id`, `double Prov_Target`,
  `double Prov_Delta`, `bool Prov_Delete`, `Usr_Id`, `Yr_Id`, `BrCode`.
- New `Td_Int_Provision_Line`: `[Key] decimal ProvLine_Id`, `decimal Prov_Id`, `decimal TD_Id`, `long TDScheme_Id`,
  `double Earned`, `double Paid`, `double Target`, `decimal IntLed_Id`, `decimal IntPayableLed_Id`, `bool ProvLine_Delete`,
  `BrCode`.

Add DbSets for the two new tables in `CSISContext`.

**DDL.** The file is `specs/ecs-extension/36-deposit-interest-calculation.sql`. It is additive and idempotent, and must be
run on every database before deploying, because `TermDeposit_Schemes` gains a column that every scheme query reads.

```sql
ALTER TABLE termdeposit_schemes ADD COLUMN IF NOT EXISTS intpayableled_id numeric(12,0) NOT NULL DEFAULT 0;

CREATE TABLE IF NOT EXISTS td_int_provision (
    prov_id      numeric(12,0) PRIMARY KEY,
    prov_date    date          NOT NULL,
    voc_id       numeric(12,0) NOT NULL,
    prov_target  double precision NOT NULL,
    prov_delta   double precision NOT NULL,
    prov_delete  boolean       NOT NULL DEFAULT false,
    usr_id       numeric(12,0) NOT NULL,
    yr_id        numeric(12,0) NOT NULL,
    brcode       varchar(11)   NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_td_int_provision_br_date ON td_int_provision (brcode, prov_date);

CREATE TABLE IF NOT EXISTS td_int_provision_line (
    provline_id      numeric(12,0) PRIMARY KEY,
    prov_id          numeric(12,0) NOT NULL,
    td_id            numeric(12,0) NOT NULL,
    tdscheme_id      bigint        NOT NULL,
    earned           double precision NOT NULL,
    paid             double precision NOT NULL,
    target           double precision NOT NULL,
    intled_id        numeric(12,0) NOT NULL,
    intpayableled_id numeric(12,0) NOT NULL,
    provline_delete  boolean       NOT NULL DEFAULT false,
    brcode           varchar(11)   NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_td_int_provision_line_prov ON td_int_provision_line (prov_id);
```

**Ledger mapping.** The same SQL sets `intpayableled_id` on each ECS branch's F, C and R schemes to the ledger the
reviewer chooses (§15.1). It then lists every mapped ledger's balance, which must be nil before the first run.

## 12. Server side (vertical slice per CLAUDE.md)

| Layer | Item |
|---|---|
| Utility | `EcsDepositInterestCalculator` (§5): `DueDates`, `Due`, `Earned`, `Provision`. Pure and shared. |
| Dto | `DtoEcsDepositInterestInput`, `DtoEcsDepositInterestRow` (schedule line), `DtoEcsDepositInterestRun` |
| Models / Context | §11 |
| Repository | `EcsDepositInterestRepository` + interface. Reads the inputs of §5.1 (`BrCode` on every alias). Writes calendar rows, trn rows, the provision run and lines, and the voucher, with its own allocator. Wired into `UnitOfWork` in three places. |
| BusinessLogic | `EcsDepositInterestHandler` + interface: `IsEcsAsync`, `RunForDayEndAsync`, `GetScheduleAsync(asOn)`, `GetRunsAsync`, `GetRunAsync(id)`, `RecheckFdPaymentAsync(dto, accId, brCode, businessDay)` |
| Wiring | `CalendarHandler` injects `IEcsDepositInterestHandler` (step 5). `TermDepositTrnHandler.GetFDPayableByTDIdsAsync` calls the calculator for ECS. `TransactionsHandler` injects `IEcsDepositInterestHandler` (cases 7, 8, 9). Register it in `Infin8.Coapp.UI/Program.cs` with `AddScoped`. |
| Controller | `EcsDepositInterestController` (`api/ecsdepositinterest`), ECS-gated |
| Page | §10 |

## 13. TSIS behaviours not carried over

- *The manual Create / View / Delete screen.* Interest due is calculated by Day End, and the view is the page in §10.
- *Delete a run until a later transaction exists.* Day End cannot be reopened, and its rows go with it.
- *The "monthly basis" calendar (`IsFDIntCalcOnMonthBasis`, next run = last + 1 month).* It is ignored for ECS: due dates
  follow each FD's value date. Both ECS branches have it off.
- *Rows dated the day before the run.* Rows are dated the Day End date and carry the due date in `InterestAppliedDate`.

## 14. Decisions proposed

1. **Provision by true-up, not by reversal.** Each month the provision ledger is brought to the target in a single
   voucher. A reversal on the first day of the next period would fall in a financial year that may not yet be open on
   1 April, and would double the vouchers. The payment postings do not change.
2. **Every month end**, so the monthly P&L is right. March is mandatory (§7, year end).
3. **One calculated row per due date**, dated the Day End date, with the due date in `InterestAppliedDate`. Rows with 0
   are never written.
4. **Due dates are counted from the value date** with `AddMonthsKeepEnd`, never chained.
5. **The provision uses the contract rate** for RDs and for FDs before maturity, assuming they are held to maturity. The
   premature rate applies only when a deposit is actually closed early.
6. **No manual calculation, no delete**, and no calculated rows for cumulative FDs or RDs before maturity.
7. **ECS only.** PCARDB keeps today's step 5 and its cut-off.
8. **Approval recheck and lock for acc 7, 8, 9 (ECS)**, as every other ECS component has.
9. **Scheme ledgers for acc 7 and 8 (ECS)**, because `map_general`'s FD ledgers are 0 at TVS.
10. **A missing ledger blocks Day End only at year end.** In other months it is a warning.

## 15. Open points for the reviewer

1. **Which ledger is Interest Payable?** `…0129` "Interest payable" is under OTHER LIABILITIES at 11005, but under group
   27 "BONUS PROVITION" at 1429. Use one ledger for FD and RD, or separate ledgers ("Interest payable on FD" / "on RD")?
   Either way its balance must be nil before the first run.
2. **Cash Certificate (C).** Confirm that it is a cumulative FD and belongs here. There is no live C deposit in `ecs_test`.
3. **Interest after maturity** on an FD or RD that has not been claimed. None is paid today. Keep it that way?
4. **Day End on a day with no transactions.** Day End steps 1–2 abort with "Pending staging data not available to day end
   process" when the day has no staging rows. Such a day cannot be ended, so neither interest due nor the provision runs.
   Fix it in this change or separately?
5. **Menu row** for `/ecs-deposit-interest` under the Term Deposit menu, or reachable by URL only like most ECS pages?
6. **`FD_Excess_IntPaid_Id`** at TVS. Its `map_general` FD ledgers are 0; confirm that this one is set, or take it from
   the scheme as well.
7. **Migrated `InterestAppliedDate`s that are not on a due date.** The first due date after such a date is paid in full.
   Accept this, or prorate the first period?
8. **PCARDB.** Adopt the same step later, once it has been checked on PCARDB data?
9. **Monthly compounding (c = 1).** `GetFDMaturityAmount` compounds monthly only over whole years (`⌊months / 12⌋ × 12`
   periods) and adds simple interest for the rest. §5.4 compounds every completed month. The provision should follow
   whichever rule fixed the FD's `MaturityAmount` when it was opened. Which one is it?

## 16. Verification (manual — the project has no tests)

Work on a copy of `ecs_test`. Branch 1429 has live RDs; create FDs A and B of §5.6 there.

| # | Scenario | Expected |
|---|---|---|
| 1 | Day End 02-03-2026 for FD A (due 28-02, a holiday) | one row of ₹600, applied date 28-02, `TDCalc_Id` = the new calendar row |
| 2 | Day End on a day with no due date | no rows and no calendar row |
| 3 | FD A with no rows since the value date, first Day End on 30-06-2026 | five rows of ₹600, due dates 28-02 to 30-06 |
| 4 | Interest payment (acc 7) on 10-04-2026, before the April due date | Maker sees nothing new and pays 1,200 (Feb + Mar). After approval, the April Day End writes ₹600 only. |
| 5 | Two acc 7 lines for FD A | the second cannot select FD A |
| 6 | Initiate acc 7, then another approval pays FD A, then approve the first | refused, with the "changed since" message shown to the Checker |
| 7 | Day End 31-03-2026 (last business day) | provision voucher Dr 068 2,692 (A + B); Dr 069 = RD C's 385 plus the 41 TVS RDs' provision; Cr 129 the total; lines saved |
| 8 | Day End 30-04-2026 | voucher of §5.6, netted per ledger; FD held drops by 265 |
| 9 | Refund RD C in May; Day End 29-05-2026 | RD C has no line; the RD delta releases its held amount |
| 10 | Scheme with `intpayableled_id = 0`, Day End on the last business day of March | Day End refused with the ledger message |
| 11 | Same scheme, Day End on the last business day of April | Day End completes; warning in the message and on the page |
| 12 | PCARDB copy (Bank_Type 1) | step 5 behaves exactly as before; no provision |
| 13 | Page "As on" 31-03-2026 | per-deposit figures as in §5.6; totals equal the run's target |
| 14 | FD B matures; Day End on the maturity date | one row = `MaturityAmount − P`; refund (acc 8) then pays it with no new calculation |

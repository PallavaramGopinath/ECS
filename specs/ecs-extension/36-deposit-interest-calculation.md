# 36 — ECS deposit interest at Day End and financial year-end

> **Final specification for implementation.** All nine decisions are recorded in §15.
> Section 2 describes the existing application. The remaining sections define ECS behaviour
> after implementation. This specification supersedes the earlier monthly accrual proposal.
> Related specs cover [demand](12-ecs-demand-calculation.md), [RD receipts](14-rs-receipt-component.md),
> [RD opening](15-rd-new-account.md), [RD refund](16-rd-refund.md) and
> [member cancellation](39-member-cancellation.md).

> **Changed 23-12-2026.** Ordinary and month-end Day Ends no longer record deposit interest. Payment,
> refund and renewal calculate interest due since the last recorded date. The financial year-end close
> still records outstanding dues and saves the annual schedule. This overrides the daily steps below
> for branches without daily interest (41a). Day End still checks the calendar through month-end.

## 1. Purpose

**Calculate accrued FD and RD interest once a year at financial year-end Day End, through
31 March inclusive.** On other month-ends, run the normal daily checks. Do not calculate
a month-end accrual or save a monthly schedule. Day Begin only opens the next working day.

| Process | Fixed deposit (FD) and Cash Certificate | Recurring deposit (RD) |
|---|---|---|
| Every business Day End | Record any missing contractual interest due through the business date, including maturity. | No daily interest credit. |
| Month-end Day End, April to February | Continue normal FD dues and mapping checks only. | Check mappings. No accrued interest calculation. |
| Financial year-end Day End | Process normal dues, then calculate earnings through 31 March, including partial periods. | Calculate earnings on eligible instalments through 31 March. Include them in the same annual schedule. |
| Approved settlement | Pay, refund or renew against recorded dues and any fresh eligible interest. | Calculate and settle refund interest under spec 16. |

**Example.** On 30 November, record an FD payment period due that day. Leave an FD period
due 1 December for its due date. Neither event requires a November accrual schedule.
At the financial year-end, use 1 April as the exclusive cutoff to include 31 March.
A payment due 1 April remains payable in April.

Record payable interest in `termdeposit_trn`. Use the existing ledger mappings for
general ledger (GL) posting only at settlement. The annual schedule generates no provision
journal, reversal or separate FD or RD Interest Payable ledger. It has no direct effect on
the Profit and Loss Account or Balance Sheet.

## 2. What exists today

### 2.1 Day End step 5 (FD)

[CalendarHandler.DayEndProcess](../../Infin8.Coapp.BusinessLogic/Concrete/CalendarHandler.cs) step 5 calls
`GetFDIdListForDayEndCalculation` and then `GetFDPayableByTDIdsAsync(…, accountId 7)`, and adds one `termdeposit_trn` row
per selected deposit. Current behaviour and limitations are summarised below.

| # | Current behaviour | Where |
|---|---|---|
| 1 | FDs are selected by `ValueDate.Day == processDate.Day`. Day Begin opens only `N` days (`CalendarRepository.DayBeginProcess`), so Day End never runs on a holiday. A due date on a holiday, or on the 29th–31st in a shorter month, is put off until the next business day with the same day of the month. The catch-up loop in `GetFDPayableByTDIdsAsync` then pays the missed periods, so the amount is late, not lost. Example: §5.6 A. | `Repository/Concrete/TermDepositTrnRepository.cs:149` |
| 2 | `TDScheme_Id < 11001400` is a cut-off for one branch. TVS (1429) scheme ids are `1429003xxxx` and never pass. At branch 11005 the ids are 30001–40001 and all pass, so its RD (40001) and Security Deposit (30005) go through the FD rules. | `TermDepositTrnRepository.cs:150` |
| 3 | A row is written for every FD selected, even when the interest is 0. For `InterestPayableFrequency = 0` the row's `InterestAppliedDate` is the **maturity date** even before maturity. | `BusinessLogic/Concrete/TermDepositTrnHandler.cs:137` |
| 4 | Due rows carry `Voc_Id = 0`. This specification retains the separation of calculation and voucher posting. | `CalendarHandler.DayEndProcess` |

Step 6 (RD) is empty. The current `CalendarHandler.DayEndProcess` allows a day with no staging
transactions to reach the interest steps.

### 2.2 Transaction time (acc 7 interest payment, 8 refund, 9 renewal)

`FixedDeposit_Payment.razor:747` calls `api/TermDeposit/GetFDPayable`. That calculates from
`Max(InterestAppliedDate)` (or the value date) to the transaction date, so it catches up whatever Day End missed. The
result is staged as JSON. On approval, `TransactionsHandler.SaveTransaction` cases 7, 8 and 9
in [TransactionsHandler](../../Infin8.Coapp.BusinessLogic/Concrete/TransactionsHandler.cs) post the **staged** figures without recomputing them. Nothing stops the same FD from
sitting in two pending lines. Cases 7 and 8 take their ledgers from `map_general` (`FD_Int_Led_Id`, `FD_Led_Id`), and at
TVS both are 0 in `ecs_test`. Case 9 takes the scheme's ledgers.

### 2.3 TSIS

*TSIS has a manual screen, `frmTDFDInterestCalculation`, with Create, View and Delete. Create runs
`GetFDPayableItems(…, 7)` for every FD as on a chosen date. It writes rows only for interest > 0, dated the day before,
and links them to a `TermDeposit_IntCalc_Calender` row through `tdcalc_id`. With "monthly basis" set
(`IsFDIntCalcOnMonthBasis`), the next run date is the last one plus a month. Delete soft-deletes the run's rows unless a
later transaction exists. No voucher is posted.*

### 2.4 Existing bookkeeping mappings

Start with the deposit in `termdeposit_master`. In the current application the master holds
`TDScheme_Id`. The matching `termdeposit_schemes` row supplies `Led_Id` for principal and
`IntLed_Id` for interest. Join on the scheme ID **and branch**. The existing
[RD ledger lookup](../../Infin8.Coapp.Repository/Concrete/EcsRdRefundRepository.cs) uses
this path. Keep the deposit's existing mapping. Do not duplicate ledger IDs on the master.

Excess interest recovered on premature closure uses the branch setting
`map_general.FD_Excess_IntPaid_Id`. The read-only check of `ecs_test` found a configured
ledger in 11005 and zero in TVS (1429). Validate each deployment separately.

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

1. **One calculation basis.** Day End, the Maker preview, Checker recheck and read-only
   schedule share the same contract and date rules. The RD settlement follows spec 16.
2. **Count each period once.** Due entries and settlement adjustments belong to the deposit's
   transaction history. The annual schedule shows cumulative amounts through 31 March.
   A schedule never advances `InterestAppliedDate`, changes principal, posts a voucher or
   creates a second source of payable interest.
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
- Additional interest after maturity unless the society's applicable rules require it (§15.3).
  Preserve the unpaid maturity amount until settlement.
- PCARDB branches.

## 5. Calculator — `Utility/EcsDepositInterestCalculator.cs`

Use a pure calculator with `decimal` working amounts. Round each contractual payout period
and each final accrued amount to the nearest rupee, half away from zero. Keep intermediate
fractions for partial periods. Preserve stored contractual amounts and the original rounding
method for existing deposits. Compare posted money to the paise.

### 5.1 Dates and input (`DtoEcsDepositInterestInput`, one per deposit)

Use calendar dates from the branch calendar. Keep these dates distinct throughout the calculation.

| Name | Meaning | Example |
|---|---|---|
| `processDate` | Open business date. Determines eligible transactions, FD dues and financial year. | 31-03-2026 |
| `periodEnd` | Coverage date for the annual schedule only. | 31-03-2026 |
| `cutoff` | First excluded calendar date for annual earnings. | 01-04-2026 |

If 31 March is a holiday and the branch closes on 30 March, only `processDate` changes.
Use 1 April as the exclusive cutoff even if the next working day is 2 April. Never advance
the branch calendar to calculate interest. At other month-ends the batch needs only
`processDate` for dues. It does not call the accrual calculator.

Use `asOn` for the inclusive transaction date limit. At Day End this is `processDate`. At payment,
refund or renewal it is the transaction business date. Income and payment data from the next
month must never enter the closing snapshot.

| Field | Source |
|---|---|
| `TD_Id`, `TD_No`, `Mem_Id`, `TDScheme_Id`, `SchemeType` | `termdeposit_master`, `termdeposit_schemes.tdschemetype` |
| `ValueDate`, `MaturityDate`, `PeriodInMonths`, `PeriodInDays` | master |
| `Amount` (P for an FD, the instalment D for an RD), `RateOfInterest` (R, % a year), `MaturityAmount` | master |
| `InterestPayableFrequency` (f), `IsDiscountRate`, `IsCompoundInterest`, `CompoundFrequency` (c) | master |
| `Calculated` = Σ `InterestCalculatedAmount`, `Paid` = Σ `InterestPaidAmount`, `Received` = Σ `DepositReceiptAmount` | valid `termdeposit_trn` rows (`!TD_Delete`, `Voc_Status = 'V'`, `Trn_Date ≤ asOn`) |
| `LastApplied` | Last reconciled interest boundary for this deposit. Ignore payment-only dates and zero-amount legacy rows that falsely mark a future maturity as covered. See §5.7. |
| `Led_Id`, `IntLed_Id` | Existing deposit master to scheme mapping (§2.4). Use `PiLed_Id` when an RD penalty applies. |

Filter every master, scheme, transaction and ledger alias by the authenticated `BrCode`.
Include valid history from prior financial years. A new financial year does not reset interest.

### 5.2 Due dates of a periodic FD

A periodic FD has f ≥ 1 and `PeriodInMonths > 0`. Its due dates are

`due_k = EcsRdReceiptAppropriator.AddMonthsKeepEnd(ValueDate, k × f)`, for k = 1, 2, …

They are always counted **from the value date**, never chained from the previous due date. Chaining drifts: an FD dated
30 Jan would go 28 Feb → 28 Mar instead of 28 Feb → 30 Mar. A month-end value date stays at month end. The last period
always ends on `MaturityDate`.

### 5.3 `Due(input, asOn)`: interest falling due up to a date

Return a list of (due date, amount). If `LastApplied` is null, start at the value date.

- **Periodic FD.** Include each `due_k` with `LastApplied < due_k ≤ asOn` and `due_k < MaturityDate`.
  Apply §5.7 for the first irregular period. For each complete period use the relevant formula.
  - Simple rate gives P × R × f / 1200.
  - Discount rate gives P × R × f / (1200 + R).

  These are the formulas of `UtilityHandler.CalculateInterestForFixedDeposit`.
- **Maturity, for every FD.** If `MaturityDate ≤ asOn` and `LastApplied < MaturityDate`: one row dated `MaturityDate`
  with amount = `MaturityAmount − P − (Calculated + the periodic rows above)`, never below 0. This is today's rule
  (`TermDepositTrnHandler.cs:128,143`).
- **Cumulative FD, Cash Certificate and day-period FD.** Only the maturity row. Type C always
  follows cumulative FD treatment. Verify its terms before enabling the scheme.
- **RD.** No periodic due rows. Apply the RD refund rules at settlement, including
  an eligible member cancellation (§9).

### 5.4 `Earned(input, cutoff)` — cumulative earnings for the annual schedule

Set `end = min(cutoff, MaturityDate)`. Include the start date and exclude `end`. For daily
interest, `days = end − start` in calendar days. A deposit with `end ≤ ValueDate` earns zero.
Once the term is complete, earnings stop at the contract amount determined below. A deposit
already closed by `asOn` has no remaining entitlement on the schedule (§7).

**Contract rule.** Preserve the opening terms and stored maturity amount for every existing
or migrated FD and Cash Certificate. Use the calculation method that determined the original
amount. Where the legacy monthly method applies, compound monthly for complete blocks of
12 months and apply simple interest for the remaining days on the accumulated balance.
Flag an unidentified method
for reconciliation before automatic processing. Never reprice an existing account.

For new ECS contracts with monthly compounding, compound **each completed month**, including
months outside a full year. Use the same method at opening, accrual, maturity, renewal and
settlement, with the appropriate premature rate when applicable. A renewal starts a new
contract after the old contract is settled. Quarterly, half-yearly and annual frequencies
use 3, 6 and 12 months respectively. Treat the existing “no compounding” value 13 as simple
interest. Do not infer compounding from the Boolean flag alone.

**Periodic FD.** Each full period runs from its start up to the day before the next contractual
due date. Use the §5.3 period rate even when the period ends just before a holiday or the
first day of the next month.

1. Start with `Calculated` as of the closing snapshot. Include any missing complete periods
   ending at a contractual boundary on or before `end` exactly once. Use the §5.2 schedule and
   §5.3 amounts in memory. A boundary after `asOn` contributes to earnings only. It cannot
   generate a due row or make the amount available for payment early.
2. For the remaining partial period, `start` is the last completed boundary, or the value date
   if none. For migrated partial periods use §5.7. Add `P × R × (end − start) / 36500`, also for a discount-rate FD. When the boundary
   equals `end`, there are zero extra days. When a boundary falls on the last day of the month
   and the FD continues, that day starts the next period.

| Other cases | Cumulative earnings |
|---|---|
| Any FD when `end = MaturityDate` | Use `MaturityAmount − P` in place of any earlier formula. Never add a further day's interest. |
| Simple cumulative FD or day-period FD before maturity | `P × R × (end − ValueDate) / 36500`. |
| Compound cumulative FD before maturity | For compounding every `c` months, let `m = CompletedMonths(ValueDate, end)` and `q = floor(m / c)`. Interest for the completed periods is `I₁ = P × ((1 + R × c / 1200)^q − 1)`. From `AddMonthsKeepEnd(ValueDate, q × c)` to `end`, add `I₂ = (P + I₁) × R × days / 36500`. Round the sum once. For new monthly contracts, c = 1. |
| Fully paid RD when `end = MaturityDate` | Use `max(0, MaturityAmount − Received)` so the final schedule agrees with the contracted maturity amount. |
| All other RDs | Use `EcsRdRefundCalculator.SimpleInterest(D, n, R)` at the contract rate, where `n = min(InstalmentCount(Received, D), CompletedMonths(ValueDate, end), PeriodInMonths)`. No partial-month daily interest or premature closure deduction. |

Cap total FD earnings at `MaturityAmount − P`. For an RD, a month from 1 March to just
before 1 April is one completed month. The cutoff completes the month but contributes
no April instalment. Neither maturity nor a completed month in this calculation triggers
a refund, renewal or change to account status.

### 5.5 Recorded payable, earnings and payments

For each deposit, sum verified, non-deleted transactions to the business date. Use
`InterestCalculatedAmount` for the additional amount recognised by each transaction and
`InterestAppliedDate` for its covered boundary. A later payment of the same amount uses
`InterestPaidAmount` without repeating the calculation.

| Schedule column | Calculation and use |
|---|---|
| Recorded unpaid interest | `Calculated − Paid`. This is the deposit's recorded balance. Investigate a negative balance and apply §8.2 at closure where relevant. |
| Earned and unpaid | `max(0, Earned(input, cutoff) − Paid)`. This includes any recorded interest still unpaid. |
| Earned but not yet recorded | `max(0, Earned(input, cutoff) − Calculated)`. Show separately for review. It cannot be drawn early. |
| Payable at settlement | Recheck recorded dues, any missing eligible periods and product-specific adjustments on the actual transaction date (§§8–9). |

Never add the first two columns together. Reconcile differences between earnings and
calculations, including migrated balances. The member's settlement uses the transaction
history and the contract. It never takes the previous schedule as an opening transaction.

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

At 31 March the two completed periods total ₹1,200. The FD continues, so 31 March earns
one day in the next period, rounded to ₹20 (₹1,00,000 × 7.2 / 36500). The schedule shows
**₹1,220** earned and unpaid. Only ₹1,200 is due.

**B. Cumulative FD.** P ₹50,000, R 8 %, compounded quarterly (c = 3), value date 15-11-2025, 24 months.

- **31-03-2026 close.** With cutoff 01-04-2026, m = 4 and q = 1. The first quarter earns
  ₹50,000 × 0.02 = ₹1,000. From 15 February through 31 March there are 45 days.
  I₂ = ₹51,000 × 8 × 45 / 36500 ≈ ₹503.01. Earned **₹1,503**.

**C. RD.** D ₹1,000, R 7 %, 36 months, value date 01-04-2025, every instalment paid in its month.

- **31-03-2026 close.** Cutoff 01-04-2026 completes 12 months. With 12 instalments received,
  n = 12 and ₹1,000 × 12 × 13 × 7 / 2400 = **₹455**. If only 11 had been received, n would
  be 11 and the schedule would show **₹385**.

**Annual schedule for A, B and C at 31-03-2026.** Amounts are in rupees. B is still running
and C has no refund. A's February and March dues remain unpaid at the close.

| Deposit | Earned and unpaid | Recorded unpaid | Earned but not yet recorded |
|---|---:|---:|---:|
| A · Periodic FD | 1,220 | 1,200 | 20 |
| B · Cumulative FD | 1,503 | 0 | 1,503 |
| C · RD | 455 | 0 | 455 |
| **Total** | **3,178** | **1,200** | **1,978** |

On 10 April, record A's ₹1,200 payment in `InterestPaidAmount` and post the settlement
voucher. On 30 April, record just the new ₹600 due on A. No April accrual is calculated
for A, B or C. The saved 31 March schedule remains unchanged.

**D. Year-end day count.** A simple day-period FD of ₹36,500 at 10% with value date
01-03-2026 earns ₹10 a day. Assume maturity after March. A cutoff of 31-03-2026 would
cover only 30 days (₹300). Using 01-04-2026 covers **31 days (₹310)**. If the FD instead
matures on 31 March, use the contracted maturity amount and exclude the maturity day.
An FD maturing on 1 April shows full term earnings on the annual schedule. Its maturity
row must wait until it falls due.

### 5.7 First interest period after migration

Reconcile the last calculation, payment and covered dates against the source ledger and
contract before the first automatic run. If the source date is the last included day, advance
it by one calendar day to obtain the next uncounted date. If it already means the next
uncounted date, use it unchanged. Retain the original history and record the interpretation.

For an off-schedule boundary, calculate only the uncovered portion from that date to the next
contractual due date, excluding the due date. Use the applicable partial-period rule and
cap the result at the contractual period amount less interest already calculated for that
period, whether paid or unpaid. Thereafter resume the original schedule
from the value date. Apply the same boundary to accrued earnings before that first due date.
At maturity reconcile to the remaining contractual amount.

For example, a ₹1,00,000 FD at 7.2% is covered through 14-11-2026. The next period starts
15-11-2026 and the next due date is 01-12-2026. The 16 uncovered days give
₹1,00,000 × 7.2 × 16 / 36500 = ₹315.62, rounded to **₹316** if the reconciled period
balance permits. Do not add a full ₹600. Flag ambiguous or inconsistent records with the
deposit number and amounts for reconciliation before processing them.

## 6. Day End: interest due (ECS step 5)

In `CalendarHandler.DayEndProcess`, call `RunForDayEndAsync` for ECS at step 5, after
transactions are complete and before the closing balances. Use the open branch's business date,
user, branch and financial year. Preserve the existing step for all other society types.
Step 6 has no separate RD credit. Include RDs in the financial year-end schedule (§7).

1. **Selection.** The branch's live FDs: scheme type F or C, `!TD_Delete`, `!AccountClosed`, `Voc_Status = 'V'`. There is
   no day-of-month test and no scheme-id cut-off.
2. **Interest due.** For each FD, call `Due(input, processDate)` even on month-end and year-end.
   Only contractual dates through the closing business date qualify. Write one `termdeposit_trn`
   row per missing positive amount. If a transaction has already recorded that period, skip it.

   | Column | Value |
   |---|---|
   | `Trn_Date` | `processDate` (the Day End date) |
   | `InterestCalculatedAmount` | the period's additional interest due |
   | `InterestPaidAmount` | 0 until a separate settlement records payment |
   | `InterestAppliedDate` | the **due date** (`due_k` or `MaturityDate`) |
   | `TDCalc_Id` | this run's calendar id |
   | `Voc_Id` | the branch zero id (`BranchScopedId.Floor(brCode)`), as spec 12's demand rows |
   | `Usr_Id`, `Yr_Id` | from Day End |
   | all other amounts | 0 / null |

3. **Calendar row.** Write one `termdeposit_intcalc_calendar` row when step 2 wrote at least one row:
   `TDCalc_Date = processDate`, `TDNextCalc_Date = null`, `BrCode`.
4. **Month-end checks.** Validate the existing mappings under §7.2. For April through
   February, finish without calculating accrued interest or writing a schedule.
5. **Annual accrual.** Only on the last business day of March, calculate and save the
   annual schedule under §7.1, even if there are no FD dues, only RDs or no staging rows.

Rules for the whole run:

- **Ids.** The handler's own branch-scoped MAX+1 allocator for every table it writes (`BranchScopedId`, like
  `EcsDemandIdAllocator`). `Trn_SlNo` is the TD's current maximum + 1.
- **Transaction.** It runs inside Day End's transaction and opens none of its own. A failure aborts Day End with
  "Deposit interest: …", the same as step 7.
- **Ordering.** Complete due entries and any annual schedule before step 9 (staging balance).
- **Catch-up is automatic.** After migration reconciliation (§5.7), record only the missing
  periods with the original due dates. Use the actual business date for each transaction.
  A previous schedule by itself never counts as interest already recorded.

## 7. Day End at month-end and financial year-end

### 7.1 When to calculate accrued interest

After the normal FD due checks, identify the last working day of the month using
`EcsDemandRepository.IsLastBusinessDayOfMonthAsync(processDate, brCode)`. Check that the
branch calendar includes all dates and holidays in the closing month. Apply the mapping
checks in §7.2 independently of the accrual calculation.

**Run the accrual calculation only when both conditions hold.**

1. The branch business date is in March.
2. It is the last working day of March for that branch.

For each live F, C or R deposit with `ValueDate ≤ processDate`, take verified transactions
through `processDate`, including today's FD dues, payments and RD instalments exactly once.
Calculate §5.5 through 31 March using the 1 April cutoff and the applicable maturity cap.
Exclude later transactions even when viewing the saved schedule after settlement.
No prior monthly schedule is needed. Use the contract and complete eligible history.

**Holiday example.** If 30 March is the final working date and 31 March and 1 April are
holidays, run the annual calculation on 30 March. Include 31 March in earnings and exclude
1 April. Record an FD period due on 31 March at the first eligible transaction or Day End
on 2 April, keeping 31 March as its applied date. Day Begin does not perform either calculation.

### 7.2 Mapping validation and close controls

- At scheme setup or modification validate the existing principal and interest mappings.
  An ID must be nonzero, active, valid for posting and belong to the same branch.
  Check the applicable penalty ledger where a penalty is posted. The excess recovery
  mapping applies when a recovery is needed (§8.2).
- On an ordinary Day End, report missing bookkeeping mappings to the operator. Continue
  interest calculations where the contract and account are identifiable. Never post an
  actual settlement with a missing required ledger.
- At **every month-end**, including March, reject Day End if any live deposit in scope
  lacks a valid principal or interest mapping. Report the branch, scheme, affected deposits
  and missing field. Check the complete account population so a missing scheme cannot
  silently remove deposits from the check. Correct the mapping and retry the close.
- Only at financial year-end, under the branch Day End lock, save one read-only schedule
  per branch and closing financial year. Include RD-only branches and branches with no
  transactions that day. Retain prior annual schedules and settlement references for audit.
  Closed deposits have no outstanding amount at the close.
- A failed close rolls back the new calculation rows, calendar entry, schedule and day
  status together. A repeat of a completed run must create no duplicates. No general
  ledger or voucher entry arises from the schedule.

### 7.3 Financial year-end on 31 March

Save the annual schedule once, before closing the financial year. Use 1 April as the
exclusive cutoff even when 31 March or 1 April is a holiday. Store the March business
date, closing `Yr_Id` and 31 March coverage date. The next financial year need not be open.

A March due amount still unpaid remains in `termdeposit_trn` across the year boundary.
A deposit earning interest through March but due on 1 April appears in March's earnings
only. When eligible in April, record the due amount once. Post the settlement voucher in
the financial year of the actual transaction. No March adjustment, April reversal, opening
interest row or reset of prior balances is required.

## 8. Transaction time for ECS (acc 7, 8, 9)

### 8.1 Maker and Checker

For FD interest payment (7), refund (8) and renewal (9), calculate on the server using the
actual transaction business date. A day-based settlement excludes that date. The year-end
cutoff never advances the payment date.

1. At initiation read the deposit, terms, posted transactions and mappings again. Compute
   missing due periods through `toDate` with §5.3 and §5.7. Return their sum in
   `FDIntCalculatedNow` and the latest newly covered boundary in `FDIntCalculatedDateNow`
   (retain the prior boundary in the preview when nothing is new). Include already calculated
   unpaid interest exactly once. Apply the premature-closure rules below where applicable.
2. Prevent another pending interest payment, refund, renewal or cancellation from settling
   the same deposit. Exclude the approving line itself. At approval lock by branch and
   account, verify the account is open and the staged date is still the open business day,
   then recalculate. Compare the dates, principal, fresh interest, payable, recovery and net
   amounts to the staged figures. Reject a difference of ₹0.005 or more or a changed date.
   Identify the deposit and tell the Checker to reject and reinitiate the stale line.
3. Record any missing interest exactly once with its applied date. Record only the actual
   interest settled in `InterestPaidAmount`. A payment of existing dues adds no new
   calculated interest. Commit the deposit movements, associated voucher and any closure
   or renewal together. On failure roll back all of them.
4. Resolve principal and interest from each deposit's existing mapping (§2.4), including
   when a voucher covers several schemes. Group the correct splits by ledger. Preserve
   the detailed account references. Apply the same reconciliation to member cancellation.
   A renewed deposit starts its own history and cannot inherit the old calculated interest.

### 8.2 Premature closure and excess interest

Retain the applicable band rate less the TD Type 3 foreclosure deduction for a premature
FD refund. Reconcile the recomputed entitlement with both previously calculated and
previously paid interest. Record the difference from earlier calculations once.
If payments exceed entitlement, deduct the excess from the principal refund and show a
separate recovery line. Never hide the recovery by flooring the settlement balance at zero.

Use the existing branch-level `map_general.FD_Excess_IntPaid_Id` for the recovery in
refund, renewal where applicable, and member cancellation. Validate it before a recovery
can post. If missing, inactive or outside the branch, block that transaction and identify
the missing mapping. Configure TVS's approved recovery ledger before enabling recoveries.
Do not copy another branch's ID.

**Example.** ₹12,000 previously paid less ₹9,000 eligible means ₹3,000 recovered.
On ₹1,00,000 principal the member receives ₹97,000 before other adjustments.
The recovery is a single credit against the mapped recovery ledger.

## 9. RD interest and refund

- Calculate accrued RD interest at financial year-end only (§5.4). Include instalments actually
  received through the business date and count completed months through the exclusive cutoff.
  Do not credit monthly RD interest, advance its applied date or create a voucher at Day End.
- At refund (account 10), use the [RD refund rules](16-rd-refund.md) and recheck at
  approval. A fully paid matured RD uses the contracted maturity amount less receipts.
  Premature and short-paid RDs follow the applicable instalment, rate band and foreclosure
  rules. Show pending penalties separately. The schedule never increases the refund.
- Record the interest in `termdeposit_trn` with `InterestCalculatedAmount`,
  `InterestAppliedDate` and `InterestPaidAmount`. The applied date is maturity for a
  matured RD and the business date for a premature refund. Allow for any previously
  recognised amounts exactly once. Reconcile exceptional migrated balances before settlement.
  Post the settlement to the existing mapped ledgers and close the RD in the same transaction.
  An RD refunded on the closing day has zero outstanding at that close.

## 10. Term Deposit → Deposit Interest Calculation

Provide a dedicated **read-only** ECS menu item at `/ecs-deposit-interest`.
Enforce the same branch and role restrictions in the menu, page and server endpoints.

| Role | Access |
|---|---|
| Admin and Checker | View schedules and history, reconcile, view and print posted vouchers, print reports and export PDF or Excel. |
| Maker | View only when explicitly authorised. No print or export. |

1. **As on.** Show recorded balances through the selected business date. Retain the
   on-demand, read-only preview of earnings for a selected date. A preview never runs
   automatically at month-end or creates a saved schedule. For a saved financial year-end,
   display the original schedule with the business date and 31 March coverage date.
2. **Deposit details.** Show member, deposit number, type, scheme, value and maturity dates,
   rate, interest applied date, calculated, paid, recorded unpaid, earned and unpaid, and the
   portion still awaiting recognition. Provide scheme and product totals, existing ledger
   references and any exceptions. Label accrued earnings separately from amounts available
   for payment.
3. **History.** Open the saved financial year-end schedule and its deposit lines. Show FD
   calculation runs and their underlying transactions. Link actual settlements to their
   committed vouchers. A calculation or schedule alone has no voucher to view.
4. **Reconciliation.** Match calculated and paid amounts to the deposit history, then match
   actual settlement splits to the mapped GL entries and voucher IDs. Check prior-year dues
   against subsequent payments. Compare like amounts only. The total earned and unpaid
   includes accruals that have no corresponding GL entry.

There are no manual calculation, posting, amendment or deletion actions. Viewing, printing
and exporting cannot change any balance or generate another voucher.

## 11. Data and deployment requirements

| Record | Purpose and controls |
|---|---|
| `termdeposit_master` and `termdeposit_schemes` | Preserve the existing mapping in §2.4 and contractual maturity figures. Retain the applicable calculation method for each contract, including legacy exceptions. |
| `termdeposit_trn` | Authoritative account-level calculated and paid interest. Link calculation-only rows to `TDCalc_Id` and genuine settlements to their `Voc_Id`. Never post an aggregate annual schedule amount here. |
| `termdeposit_intcalc_calendar` | Map the entity to the actual table spelling (§2.5). Save the run ID, date, branch, user and financial year when due rows are written. Check by branch and date. |
| Annual schedule history | One immutable close per branch and financial year. Retain the actual business date, calendar coverage date, financial year, user, totals and per-deposit figures from §10. Retain the mapping and calculation basis used at the close. These are reporting records only. |

Create no new payable ledger, payable-ledger mapping, provision journal or reversal process.
Keep history independent of account transactions so reprinting a closed schedule cannot
generate dues. Preserve the source data for migrated deposits, their reconciled starting
boundary and the applicable legacy method. Use a durable rule identifier for new contracts
so a later change in scheme terms cannot alter existing obligations.

At implementation, coordinate additive PostgreSQL changes for schedule history, contract
rules and the ECS menu in `specs/ecs-extension/36-deposit-interest-calculation.sql`.
Make setup repeatable and compatible with live PCARDB data. Use branch-scoped identifiers,
filter each table by branch and enforce one completed schedule per branch and financial year.
No ledger should be created or reclassified by the setup script.

## 12. Application responsibilities

| Component | Responsibility |
|---|---|
| Shared calculator | `EcsDepositInterestCalculator` resolves the contract rule, due dates, missing dues, cumulative earnings and schedule columns. Use the same calculation basis for ECS opening and renewal. Keep existing RD opening and refund rules. |
| Repository | Load verified branch data, mappings and legacy history. Store calculated rows, the calculation calendar and read-only schedules inside Day End's transaction. |
| Day End | `CalendarHandler` calls the ECS deposit interest handler at step 5. Propagate warnings and blocking errors to the operator. Leave the demand step independent. |
| Settlement | `TermDepositTrnHandler`, `TransactionsHandler`, RD refund and member cancellation recheck eligible figures and book each approved transaction once. Preserve the existing posted voucher printing and reprint workflow. |
| Server and client | Register the handler in `Infin8.Coapp.UI`. Expose authorised read-only schedule, history, reconciliation and export endpoints through `EcsDepositInterestController`. The Blazor client uses HTTP. |

## 13. TSIS behaviours not carried over

- *The manual Create / View / Delete screen.* Interest due is calculated by Day End, and the view is the page in §10.
- *Delete a run until a later transaction exists.* Day End cannot be reopened, and its rows go with it.
- *The "monthly basis" calendar (`IsFDIntCalcOnMonthBasis`, next run = last + 1 month).* It is ignored for ECS: due dates
  follow each FD's value date. Both ECS branches have it off.
- *Rows dated the day before the run.* Rows are dated the Day End date and carry the due date in `InterestAppliedDate`.

## 14. Implementation and rollout checks

- Reconcile existing balances, legacy applied dates, including future zero-value maturity
  markers, and the original compounding method before the first automatic calculation.
  Keep the signed-off migration basis available for repeat calculations and audit.
- Verify principal, interest and applicable penalty mappings in each branch. Configure the
  separate excess recovery setting at TVS. Verify Cash Certificate terms with a representative
  account and check the applicable society rules on unclaimed deposits.
- Compare a trial close and subsequent payments with the account history in a test copy.
  Exercise retries, holiday cutoffs and the March to April transition. Confirm existing
  PCARDB and housing society results are unchanged.

## 15. Final decisions

| # | Subject | Approved rule |
|---|---|---|
| 1 | Interest payable | Calculate FD and RD accruals at financial year-end Day End only, through 31 March. Keep deposit-level interest in `termdeposit_trn.InterestCalculatedAmount` and `InterestAppliedDate`. Deduct `InterestPaidAmount` to obtain the recorded unpaid balance. Reuse the deposit master's existing ledger mapping (§2.4). Create no separate FD or RD Interest Payable ledgers. |
| 2 | Cash Certificates | Treat type C as a cumulative FD under its contract. Include it in the annual schedule through 31 March. Settle at maturity or approved premature closure. |
| 3 | Unclaimed deposits | Stop contractual accrual at maturity. Preserve unpaid entitlement. Apply further interest only where the society's applicable rules require it, under a separately specified rule. |
| 4 | Missing mappings | Validate at scheme setup, warn at ordinary Day End and block every month-end, including March, until the required bookkeeping mappings are valid. |
| 5 | Access | Add **Term Deposit → Deposit Interest Calculation** as a read-only menu, with history, reconciliation, voucher viewing, printing and exports (§10). |
| 6 | Excess FD interest | Keep the branch recovery mapping, configure TVS and enforce it when recovery is required (§8.2). |
| 7 | Migration | Reconcile the date convention and amounts. Prorate only the first uncovered irregular period and resume the original schedule (§5.7). |
| 8 | Rollout | ECS only. Defer PCARDB adoption to a separate review. Leave housing society processing unchanged. |
| 9 | Compounding | Preserve existing contract methods and maturity amounts. For eligible new monthly contracts, compound every completed month (§5.4). |

## 16. Verification (manual — the project has no tests)

Use a copy of `ecs_test`. For tests 7–9, isolate A, B and C from §5.6. On a branch
with other live deposits, reconcile their totals separately. Run scenarios independently
unless a test refers to the previous close. These are acceptance criteria for implementation.

| # | Scenario | Expected |
|---|---|---|
| 1 | Day End 02-03-2026 for FD A (due 28-02, a holiday) | one row of ₹600, applied date 28-02, `TDCalc_Id` = the new calendar row |
| 2 | Ordinary Day End with no FD due or overdue | No FD memo, calculation calendar row or annual schedule. |
| 3 | FD A with no rows since the value date, first Day End on 30-06-2026 | five rows of ₹600, due dates 28-02 to 30-06 |
| 4 | Interest payment (acc 7) on 10-04-2026, before the April due date | Maker sees nothing new and pays 1,200 (Feb + Mar). After approval, the April Day End writes ₹600 only. |
| 5 | Two acc 7 lines for FD A | the second cannot select FD A |
| 6 | Initiate acc 7, then simulate a concurrent posting changing the balance before approval | Reject the stale figures and identify FD A to the Checker. |
| 7 | Day End 31-03-2026 | One FY 2025–26 schedule. A ₹1,220, B ₹1,503, C ₹455. Total ₹3,178 including ₹1,200 recorded unpaid. No GL posting. |
| 8 | After test 7 pay ₹1,200 on 10 April and close 30-04-2026 | Settlement posts once in FY 2026–27. Record ₹600 newly due on A. No FD or RD accrual run, saved April schedule, reversal or close voucher. |
| 9 | After test 8 refund C on 30-05-2026 before Day End | Record eligible refund interest and payment once. No May accrual. The March schedule remains unchanged. |
| 10 | Missing principal or interest mapping on the last business day of March | Block the entire close. Identify the scheme, account and field. Correct and retry successfully. |
| 11 | Same missing mapping on an ordinary April day and at April month-end | Warn on the ordinary day, block the month-end. A settlement missing its required mapping always fails. |
| 12 | PCARDB or housing society branch | Existing Day End and contract treatment continue unchanged. ECS menu and endpoints are unavailable. |
| 13 | Reopen March history after April payments | Show the original March figures. Reprinting or exporting changes no rows. |
| 14 | FD B matures; Day End on the maturity date | one row = `MaturityAmount − P`; refund (acc 8) then pays it with no new calculation |
| 15 | Year-end Day End on 31-03-2026 for D with 1 April a holiday | Use 01-04-2026 as the cutoff. Include all 31 days of March, giving ₹310. |
| 16 | Periodic FD of ₹1,00,000 at 7.2% with a monthly period starting 01-11-2026 | No accrual run on 30 November. Record ₹600 due on 1 December once on the first eligible transaction or Day End. |
| 17 | Close 27-02-2026 with only A and no staging rows | No February accrual or schedule. Catch up the 28 February due amount as in test 1. |
| 18 | Mark 31 March and 1 April holidays with 30 March the last working day | Save the schedule on 30 March through 31 March. Catch up a 31 March due date on 2 April with the original applied date. |
| 19 | C has 11 instalments by March close and a late receipt on 1 April | March earnings ₹385. The later receipt leaves March history unchanged. No RD interest transaction until settlement. |
| 20 | Deposit matures on 1 April or closes on 31 March | Show full eligible earnings for 1 April maturity without early payment. A deposit settled on 31 March has zero outstanding. |
| 21 | Fail a schedule write and retry Day End twice | Failure leaves the day open. One committed schedule, no duplicate due rows or vouchers. |
| 22 | Day End on 29-02-2028 and 31-03-2028 for a daily FD active since 01-02-2028 | No February accrual. At year-end include 60 days through 31 March, counting leap day once. |
| 23 | RD-only branch with no transactions in March | Save one March schedule. No FD calculation row, RD interest credit or voucher. |
| 24 | Cash Certificate held past maturity | Accrue through the term, record maturity interest once and retain unpaid dues. No further default accrual. |
| 25 | Excess interest recovery of ₹3,000 in TVS | Missing recovery ledger blocks settlement. After configuration, ₹1,00,000 principal yields ₹97,000 net, with one recovery credit. |
| 26 | Migrated cutoff of 15 November in §5.7 | Calculate ₹316 if the reconciled balance permits. Resume normal periods. Flag unclear coverage and prevent duplicate calculation. |
| 27 | Legacy and new monthly compound contracts for 18 months | Preserve the legacy method and maturity amount. Compound all 18 completed months on an eligible new FD. |
| 28 | Menu and role tests | Admin and Checker can view, print and export. An authorised Maker can only view. Enforce permissions on direct API calls. |
| 29 | Calculation and later settlement of the same due amount | Calculated interest appears once. The settlement reduces unpaid interest using the actual payment. Only settlement creates GL entries using the correct deposit mapping. |
| 30 | Two schemes on a single voucher, including a branch with similar IDs elsewhere | Use each deposit's own branch and mapped ledger splits. Reject cross-branch access and invalid mappings. |

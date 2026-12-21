# 41a — ECS Day End interest and salary demand

**Technical specification · Decisions A–H approved · 20 December 2026 · ECS branches only**

[Spec 41](41-interest-calcualtion-demand-calculation-day-end.md) defines the operator workflow and remains the functional acceptance baseline. The project owner approved all eight decisions on 20 December 2026 after reviewing the examples in §12. This approval establishes the ECS business rules. Implementation, schema review and acceptance testing remain separate work.

## 1. Approved decisions

| ID | Approved rule | Operational effect |
| --- | --- | --- |
| A | Round cumulative entitlement at the existing product precision, then post the difference (§3). | Daily entries reconcile to the contractual calculation. Fractions survive intervening closes. |
| B | Track accrual, contractual due date and overdue eligibility separately (§2). | Daily accrual alone cannot trigger payment, arrears or penalties. Apply each scheme's due dates, grace, day count and overdue rules. |
| C | Compute EMI principal using the instalment period's contractual ordinary interest before collections (§4). | A daily accrual or an interest payment does not enlarge principal due. |
| D | Recognise deposit earnings daily and release them on contractual dates (§5). | Apply each scheme’s method for incomplete periods and early settlement. Record signed adjustments with a link to the original earning. |
| E | Preserve the requested sundry amount and cap actual recovery at the remaining debtor balance (§7). | Apply existing allocation priority, then send true excess to the mapped creditor. |
| F | Assign earnings to the earning year, demand calculations to the calculation year, demand entries to the due year and vouchers to the settlement business year (§8). | March can produce April-dated subledger entries. April must be configured before March close. |
| G | Block unresolved balance-changing work, use audited corrections for exceptional reversals and retain issued list versions (§§6, 9–10). | Block direct deletion of final entries, including expired-member changes that invalidate a posting. Preserve the original and any authorised correction. |
| H | Treat days between month-end and a later scheduled due date as a projection (§8). | Include the estimate in the salary list total and display it separately. Reconcile to actual earnings at recovery and collect only eligible earned interest. |

Where a required product rule or historical boundary is unknown, report the affected account and stop activation or close. Never infer a rate, due date or zero balance from missing configuration. Preserve PCARDB and housing society paths, reports and historical rows.

## 2. Ledger contract

Use the branch business date throughout. Distinguish **when interest was earned**, **when it becomes due** and **when cash moved**. A ledger entry may cover several calendar days. Each component has its own coverage and due schedule.

| Event | Effect on unpaid earnings | Effect on amount due | Money movement |
| --- | --- | --- | --- |
| Accrue | Increase by the earned difference | None until release | None |
| Release on contractual date | None | Move the eligible unpaid portion from accrued to due | None |
| Become overdue | None | Reclassify the unpaid due portion when the contractual threshold passes | None |
| Settle | Reduce by the amount settled | Reduce the allocated amount once | Existing verified transaction |
| Correct | Signed difference against a referenced event | Adjust the affected unpaid allocation once | Any cash or recovery follows its authorised transaction |

Overdue is a subset of due. For each account, head and period, reconcile opening unpaid + earned + signed corrections − settlements = closing unpaid = accrued but not due + unpaid due. Separate overpayments as recoverable or credit balances. Do not mask them with a zero floor. Releasing ₹100 already accrued changes unpaid earnings by ₹0. Associate settlements with their periods, applying approved arrear/current priority. Preserve those allocations on reversal.

- Record earned amounts once in the account ledger. Use loan ordinary and penal calculation fields, member deposit interest and penal calculation fields, and term deposit interest and penal calculation fields as appropriate. Keep the interest owed to a depositor separate from penalties the member owes. Identify any additional interest-bearing product, ledger, direction and calculator in the branch inventory before rollout.
- Store the actual due date separately from the exclusive earned-through cutoff. A release can be derived from scheduled allocations or recorded as a zero-value event. Never write the earned amount again. A demand references its underlying allocations. A demand date stamp alone cannot advance earned coverage.
- New daily records use a distinct accrual classification. Preserve existing loan transaction status meanings, especially issue, receipt and demand. A demand-only row uses the existing demand convention. Avoid overloading a monetary field as a status.
- All Day End interest and demand rows use the branch zero voucher ID where required, verified status, authenticated operator and explicit branch and year. Receipt, payment, disbursement and collection fields stay zero. Allocate no voucher number, header, detail, provision or cash movement. Existing unrelated verified vouchers remain untouched.
- Provide one shared account projection for demand, receipt preview, Checker recalculation, appropriation, closure, refunds, maturity, balance enquiries, ledger prints, reports and annual schedules. Return earned, unreleased, due, overdue, settled, adjusted and projected amounts separately. Replace raw sums wherever they currently imply collectability. Include valid legacy entries exactly once using §10.

## 3. Daily calculation and rounding

Let B be the open business date. Let T be B on ordinary days and the calendar month's last date on its last working day. The exclusive cutoff E is T + one calendar day. For a March close E is 1 April. Validate the complete branch calendar through month-end. A missing day is an error. On reopening, include any holiday gap from the first uncovered day. Do not move an instalment date because a branch is closed.

1. Read verified, non-deleted branch transactions, terms and effective rate history. Reflect transactions effective on B before calculating that day's balance. A receipt that already calculated interest through B − 1 leaves B for close. Honour any earlier expiry, interest stop, maturity or verified settlement cutoff. Exclude closed periods while retaining unpaid rights.
2. For each account and head use intervals [start, end), split at changes in effective balance, rate, penalty eligibility, contract period, financial year and stop dates. Keep the contractual rounding anchor across business days, rate changes and partial payments unless the contract explicitly closes the calculation period. Preserve the applicable product's original day basis and compounding conventions.
3. Calculate the exact cumulative entitlement from that anchor to E using decimal arithmetic, retaining unrounded intermediate values. For the existing day-based loan formula sum balance × annual percentage × days / 36500. Round only the cumulative result at the contractual precision and midpoint rule. Existing loan rounding is whole rupees, midpoint away from zero. Preserve other products' distinct rules.
4. **Amount to record = rounded cumulative entitlement − net earned amount already recorded for that same calculation period**, including verified receipt calculations, prior daily rows and corrections. Collections reduce unpaid amounts separately. A settlement must never cause interest to be earned again. For multiple periods sum their individual differences. Retain precision across year boundaries without carrying March earnings into April.
5. Persist coverage even when the difference is zero. A zero checkpoint creates no fictitious monetary transaction. An unexpected negative difference blocks close for reconciliation. Approved corrections and contractual early closure adjustments follow §§5 and 10.
6. A verified rate change is effective from its stated date. A retrospective change requires a fresh calculation over affected intervals and an audited adjustment. Never silently edit closed dates, approved schedules or past vouchers.

**Rounding fixture.** ₹10,000 at 10% for 30 days gives ₹82.191780… before rounding. The whole-rupee cumulative targets on days 1, 2 and 3 are ₹3, ₹5 and ₹8. Entries are ₹3, ₹2 and ₹3. Day 30 cumulative interest is ₹82. Rounding each day independently would charge ₹90.

## 4. Loans, penalties and EMI

Apply the [loan calculator](../../Infin8.Coapp.BusinessLogic/Concrete/EcsInterestCalculator.cs) to every eligible loan, including loans outside salary demand. Preserve principal application rules, effective rates, frequency, advance principal, expiry and disbursement dates. Include open zero-principal loans with outstanding interest or penalties. Exclude closed loans from new demands.

- Keep independent ordinary and penal coverage. For penalty application 2 use eligible overdue principal. For application 3 add only eligible overdue ordinary interest after its due and grace rules. For 0 or 1 charge no penalty. Split a segment when eligibility changes even without a transaction. Do not charge penalties on unreleased interest or on penalties.
- Partition unpaid interest by contractual instalment period. Unpaid older periods are arrears, current-period interest remains current even if already accrued. Subtract collections once against their allocated components. A pending future estimate stays separately identifiable. Replace the assumption that all calculated interest is arrears in [demand](../../Infin8.Coapp.BusinessLogic/Concrete/EcsDemandCalculator.cs) and [recovery](../../Infin8.Coapp.BusinessLogic/Concrete/EcsRecoveryHandler.cs).
- For a regular EMI, start with max(0, instalment − full ordinary interest attributable to this instalment). Then apply the existing advance principal adjustment and cap at outstanding principal less principal arrears. Keep final instalment, bullet, frequency and equal principal rules. Interest arrears and penalties sit outside this EMI split. If a later due date requires an estimate, use the same identified projection in both the split and the displayed interest.
- For a ₹5,000 EMI with ₹800 period interest, demand ₹4,200 principal and ₹800 interest. If ₹200 interest was already collected for this period, demand ₹4,200 and ₹600. Previously accrued ₹800 creates no further interest charge.
- On a qualifying loan demand row set Trn_Status = 'D', demand ID, scheduled transaction and due dates, current principal and only genuinely unrecorded earned components. Stamp IntCalc_Date with the scheduled exclusive cutoff even for zero interest and PICalc_Date only when applicable. A pure arrear carries forward without a second charge. Daily accruals, future-dated demand stamps and projections must be distinguishable when finding the next uncovered day.

## 5. Deposits and RD

[Spec 36](36-deposit-interest-calculation.md) governs contractual calculations, maturity and migration. Spec 41 changes accrual frequency. Preserve the existing contractual schedule, applied dates and annual snapshot. Never compound solely because a daily ledger row exists.

| Product | Daily entitlement and release |
| --- | --- |
| Periodic FD | Use the contract's cumulative entitlement for completed periods and its prorated incomplete period. Release only unpaid contractual dues on their actual applied dates. |
| Cumulative FD and cash certificate | Compound at contractual boundaries. Accrue the incomplete period using spec 36. Release at maturity or approved early settlement. |
| RD | Use verified instalment dates, balances and contractual maturity/refund calculation. Keep payable earnings separate from instalment demand and member penalties. |
| Member deposit | Bind each scheme to its rate history, balance basis, qualifying dates, day basis, precision, credit frequency and closure rule. Recompute entitlement using that basis. Do not assume every scheme uses daily closing balance. |
| Member deposit and RD penalties | Preserve existing monthly default assessments where applicable. Assess once per eligible missed period, never once per day. For a contractual daily penalty accrue only the eligible overdue balance and release under its own schedule. |

When the contractual date arrives, reconcile the amount due to cumulative accrual and post only a genuine rounding or entitlement difference. Preserve InterestAppliedDate for contractual application. On a holiday distinguish the effective due date from the later processing date. Stop earnings at maturity unless an explicit post-maturity rule applies. For an FD due 1 April, accrue through March in March, release once when eligible in April.

At premature closure or RD refund recompute contractual entitlement through the approved cutoff using the applicable closure rate and penalties. Compare against all accrued and settled amounts. Record a linked signed adjustment for the difference, pay only the remaining entitlement and route overpaid interest through the approved recovery mapping. A missing required mapping blocks settlement. Recalculate on Checker approval. A closed account must not accrue again at Day End.

At March close save one immutable schedule per branch and closing year, including opening unpaid, period earnings, corrections, paid, closing unpaid, due and unreleased portions per deposit. Reconcile to the ledger through 31 March. Preserve later payment traceability. Never post the annual total again.

## 6. Salary demand lifecycle

### Preliminary and issued lists

Use the [existing demand handler](../../Infin8.Coapp.BusinessLogic/Concrete/EcsDemandHandler.cs) for preview and save. Resolve the target from the previous **final** demand's scheduled next date, preserving the agreed day and month-end convention. For the first period default to the first of next month. A verified empty final period also advances the schedule using its completion record. A preliminary, deleted or superseded calculation never advances it. Detect gaps, duplicate schedules and legacy manual postings for the target before deriving a later target. Fail with the affected period if the target is outside the expected next month.

- Allow repeat preview, save, delete and reissue before close. Enforce one active master per branch and due date. Save master, details and one office status per represented office atomically with posting, appropriation and recovery flags clear. Preserve the stop list and existing edit restrictions. Preliminary work must never change account dates, ledgers, balances or vouchers, or prevent ordinary transactions.
- In [Demand reports](../../Infin8.Coapp.UI.Client/Pages/Reports/ReportsDemand.razor), allow the recovery list independently of appropriation. Produce separate office outputs with the spec 41 fields, calculation ID and **Preliminary salary demand** label. Preserve exactly the displayed identities, components, exclusions, totals, generation time, operator and version per office for reprint. Distinguish generated from confirmed dispatch. Do not infer dispatch from printing or send replacements automatically.
- Soft-delete only unposted calculations. Deactivate master, details and statuses together. Retain historical versions for read-only audit under branch access controls and the approved retention policy. A deleted snapshot can never supply recovery or carry-forward data.
- Remove manual posting and ordinary posted deletion from the page. Reject Post/{id} and DeletePosted/{id} server-side for every role including Admin. Guard DeleteCalculation, expired-member delete/revoke and other mutation paths against changing a final set. Until an exceptional correction is approved, block changes to protected rows. Replace obsolete manual-post guidance in recovery, reports, validation and help text.

### Finalisation under the close transaction

1. Validate all previous live periods and each office's saved recovery, including completed nil recoveries. Check detail/status consistency and conflicts, without relying on a limited history page or just the latest master flag. A genuine zero close has no outstanding offices. Stop on unresolved earlier periods or an existing manually posted target.
2. Capture only active target preliminary sundry lines (§7). Deactivate that calculation and its details and offices together, retaining a supersession link. Rebuild loans, deposits and RD from closing facts, including new eligible accounts. Skip the debtor balance query entirely. Apply current stop and inactive rules. Eligible account entries remain, while excluded members contribute zero to salary lists and appropriation.
3. Save a new master with calculation date B, scheduled due date and next date. Generate details and one active status per represented office. Post current member contributions and RD instalments with only unrecorded penalties. Use the final demand ID on supported rows. Preserve original requested lines separately from later recovery revisions. Keep all office recoveries pending until saved under existing rules, including nil cases.
4. Reconcile each account and component to unpaid allocations, principal or contribution, projections, exclusions and any newly posted difference. Gross demand = collectible salary list total + excluded total, with each arrear counted once. Demand totals can exceed newly posted amounts because of prior accruals. Mark IsDemandUpdated true only after all checks pass.
5. If complete validated inputs produce no lines, persist a zero-result close with due date and next date, no demand ID or artificial office or ledger rows. All-stopped lines are a real demand with zero salary deduction. Missing configuration, a failed query and a skipped calculation are errors.

## 7. Sundry debtors and recovery

For each active preliminary S line identify (branch, due date, member, Debtor_Led_Id). Reject duplicate keys, ambiguous mappings, negative amounts and unsupported precision. Copy positive Debtor_Total unchanged to the final line, preserving its component breakdown and counting it once. Omit zero or absent lines. Never substitute an older deleted version or a recalculated balance.

Write one verified demand-only mem_trn row per positive key with matching Mem_Id and Led_Id, scheduled date, debtor classification, exact Demand_Amt and zero Pmt_Amt and Rpt_Amt. Link it to the final calculation through §10. Compare outstanding immediately before and after using valid payments less receipts. Demand_Amt is excluded from running balances, arrears and receipts.

At upload, appropriation, revision and save revalidate branch, live final status, office, member, stop status and prior saves. Apply [spec 13a](13a-ecs-recovery-appropriation-modifications.md) and [spec 34](34-recovery-appropriation-books-of-accounts.md) to actual collections. Preserve Maker/Checker permissions and separation rules. Recompute at Checker save under the lock. If the approved allocation changed, return it for fresh appropriation. Never silently transfer a changed allocation.

- Cap each debtor allocation at the lesser of remaining requested amount, available remittance and positive verified outstanding on that ledger. Respect later verified receipts as well as the effective receipt date so backdating cannot produce a credit. Apply existing remaining-head priority and shortfall rules. Send true excess to the mapped suspense creditor. A missing required mapping stops save.
- Example with no other heads eligible — requested ₹500, intervening receipt ₹200 against ₹500, final demand ₹500, outstanding ₹300. A ₹500 remittance credits debtor ₹300 and creditor ₹200. Debtor outstanding becomes zero. A ₹250 remittance instead leaves ₹50 outstanding. No second debtor demand is generated from the shortfall at close.
- A closed loan cannot be reopened by a remittance. Respect spec 13a receipt dating and interest through receipt date minus one. Exclude future earnings from recovery. Where a backdated settlement affects closed accruals, recompute the difference and require an authorised current-period correction before saving. Never rewrite history or silently advance a receipt because of a daily checkpoint.
- Only the positive actual recovery produces its existing balanced adjustment voucher with both numbers, printable copies and read-only reprint. Nil recovery records completion without a fabricated monetary voucher. Guard saved-recovery reversal where subsequent final periods depend on it.

## 8. Dates and year ownership

| Record | Effective date | Approved financial year |
| --- | --- | --- |
| Daily earnings, coverage and annual schedule | B with coverage through T | Closing business year |
| Preliminary or final master, detail and office tracking | Calculation date, separate scheduled due date | Calculation year |
| Demand ledger rows including sundry | Scheduled due date | Year containing due date |
| Actual receipt subledger | Effective date under spec 13a | Year containing effective date |
| Actual recovery voucher | Verified settlement business day | Settlement business year |

Resolve years from the branch calendar. Validate year configuration and explicit permission for future-dated demand entries. They create no April cash or voucher and must be excluded from March closing and opening balance computations until effective. If year setup is incomplete, stop before replacing the preliminary demand. Make April recovery and reports locate March-created demands by branch, demand ID and due period across years. Retain a calculation-year history view. Reconcile any difference between receipt and voucher years explicitly. Never change a closed year's totals through an ordinary recovery.

For 30 November close and 1 December due, earned coverage ends at 1 December exclusive, even if reopening is later. For 5 December due, compute a separate estimate for [1 December, 5 December) using closing facts and known contractual events. Store assumptions and amount per account. Exclude it from November earnings, paid or overdue amounts and earned coverage. Replace estimates with actual daily earnings in the recovery calculation without rewriting the issued list or original final demand. Reconcile any variance through revised allocation and shortfall/excess handling. Apply the same rule across 31 March.

## 9. Close protocol and concurrency

Extend [BusinessDayController](../../Infin8.Coapp.UI/Controllers/BusinessDayController.cs), [DayEndProcess](../../Infin8.Coapp.UI.Client/Pages/DayProcess/DayEndProcess.razor) and [CalendarHandler](../../Infin8.Coapp.BusinessLogic/Concrete/CalendarHandler.cs). Keep the live UI host, existing Admin authorisation and authenticated branch, operator, date and year checks.

1. **Preview.** Read-only server response identifies branch, B, T, financial year, month/year-end flags, target due date, active preliminary ID/version and a short-lived confirmation token bound to these facts and operator. Display exactly one spec 41 dialog using the applicable text. Cancel has initial focus. Escape, dismissal or Cancel sends no close request. Disable repeat submission. Day Begin remains unchanged.
2. **Serialize.** Continue starts one database transaction and acquires the existing transaction-scoped branch lock before mutable reads. Every competing writer must use the same lock and recheck the open day after waiting, including Checker posting, loan/deposit settlement, recovery, demand edits, stops, reversals and relevant calendar changes. Use consistent branch then account lock order. Different branches remain independent.
3. **Replay or validate.** After authorisation and locking, look up a committed close for the requested branch and date before rejecting a now-closed day. Return the stored result for a completed retry. For fresh work revalidate the confirmation, open day, year, calendar and target version. Changed facts require fresh confirmation. A closed date without a matching completion record requires reconciliation.
4. **Check pending work.** Inspect branch master and detail rows through B and independent approval queues. Block active I or M staging, pending Checker approval, unresolved mismatches, orphan details and unknown active statuses. Include unresolved prior office recoveries at month-end. Verified V transactions enter balances once. Exclude definitively cancelled, rejected or deleted work only if it has no outstanding effect. Confirm status meanings per module before rollout. Show transaction ID, office or account and reason. Confirmation never approves work.
5. **Calculate.** Run §§2–5 even without staging. Flush within the shared unit of work when later reads depend on new entries. Reconcile persisted amounts by account, product and head to separate payable and receivable totals. Missing required inputs or mappings and calculation warnings affecting completeness block every close. In March reconcile opening, year movements and closing balances to the annual schedule and loan totals.
6. **Finalise.** Run §§6–7 only at month-end. Ordinary closes leave preliminary records untouched. Save closing balances, archive verified staging, update the calendar exactly once and persist the result. Commit once. Do not call public handlers that start or commit their own transaction. Any failure rolls back all work including checkpoints, annual snapshot, supersession, office statuses, balances, history and calendar.
7. **Report.** Return the structured §10 result before navigation to login. Provide authorised read-only lookup after disconnect. Errors identify date, stage and affected account, office or period without exposing credentials. A failed attempt requires a fresh confirmation. Never silently return success on a blocked calculation.

## 10. PostgreSQL design, migration and corrections

Names below are proposed logical structures. Prepare a separately reviewed, repeatable companion SQL script during implementation. Verify deployed types, constraints, branch IDs, zero IDs, legacy duplicates and index predicates first. Use the existing repository and unit of work, with no EF migrations. Never make legacy rows subject to new ECS-only defaults or uniqueness assumptions.

| Structure | Required data and integrity |
| --- | --- |
| Account ledgers and ecs_interest_event | Keep monetary amounts in loan_trn, deposit_trn, termdeposit_trn or the appropriate product ledger. Link each new earning to one ledger row by branch, ledger type, row ID and head. Store account, direction, event kind, business date, year, inclusive start, exclusive end, anchor, rule/rate version, due and overdue dates, source and correction reference. Prevent overlapping original earned intervals per branch, product, account and head. Allow linked corrections without extending coverage. |
| ecs_interest_coverage | Unique branch, product, account and head. First uncovered date, rounding anchor, precise accumulated inputs or reproducible source references, cumulative posted target and version. Update atomically with ledger events. Retain history including zero checkpoints for reconstruction. |
| ecs_interest_allocation | Link earned portions to contractual periods, release dates, demand lines, settlements and reversals. Uniquely identify source, destination, head and allocation kind within branch. Reject over-allocation and duplicate releases. Keep projections separately flagged and excluded from earned sums. |
| mem_trn and demand linkage | Widen Demand_Amt to numeric(18,2) with matching decimal model and DTO handling. Validate legacy range before conversion. Preserve existing values. Store the final demand reference on supported ledgers and use a branch-scoped link table elsewhere. Unique sundry key per branch, due date, member and debtor ledger for new final entries. |
| Demand master, details, statuses | Retain existing flags. Add origin, version, replacement reference, reason, timestamp and operator. Enforce one live master per branch and due date, one active status per branch, demand and office, and unique active component keys at the correct account or debtor ledger grain. Preserve historical duplicates separately for review. |
| Issued office snapshot | Immutable branch, demand ID, office, version, generation time, operator, display data, totals, exclusions, format/template version and dispatch evidence if available. Retain a reproducible copy and control access as member data. |
| ecs_day_end_summary | Unique branch and business date. Store operator, year, cutoff, completion time, rule version, counts, ordinary, penal and correction breakdowns by direction, separate daily payable and receivable totals, year reconciliation and annual schedule reference, outcome (ordinary, final, verified zero), replaced and final IDs, due and next dates, member and office counts, gross, excluded, projected and salary totals. Store the committed response for retry. |
| Existing annual deposit schedule | Unique branch and closing year. Preserve historical payloads, record schema version and link the closing summary. |

Use exact decimal monetary comparisons at the approved product precision. Keep calculation inputs at sufficient precision to reproduce cumulative rounding. Validate double-based legacy values at the conversion boundary, including Debtor_Total, and reject non-finite or unrepresentable amounts. Never silently round a saved debtor amount to fit a column. Index branch and account with effective date, and branch with due date and status. Verify query plans against a representative full branch close.

### Rollout and exception handling

1. Inventory every account type, rate and balance basis, mapped ledger, transaction status and consumer of calculation amounts and dates. Document approved product rules, incomplete-period treatment and tests. Reconcile valid transaction dates, prior receipts, calculated interest, unpaid amounts, due dates, historical demand stamps and existing annual schedules per branch and head.
2. On a restored development copy derive the first uncovered date and rounding anchor from confirmed legacy date semantics. A date may mean last included day, exclusive cutoff or contractual due date. Do not use a blanket maximum date. Preserve earlier unpaid earned balances without re-earning them. Prorate only the first irregular uncovered interval under spec 36. Block ambiguous histories and conflicting manual postings for explicit resolution.
3. Rehearse schema conversion, backup and restore. Compare row counts, value totals, running balances and stored report results before and after. Enable per ECS branch only after a shadow calculation reconciles representative ordinary, monthly and March closes, including an opening April day. A shadow run must leave operational data unchanged.
4. Establish a cutover business date and verified opening checkpoints. Prevent simultaneous old and new writers. Before the first committed close, rollback may restore the validated pre-cutover state. After live posting preserve records, suspend affected closes, reconcile and use approved compensating entries. Never narrow Demand_Amt after paise values exist.
5. Exceptional changes require an authorised request, separate approval, reason, original and correcting IDs, effective date and audit trail. Recalculate downstream interest, demand and recovery impacts. Correct on an open day under the same lock. Block unsupported changes, including expired-member deletion or revoke that would invalidate a final posting. Never silently remove a settled entry or revise a closed snapshot.

## 11. Acceptance and regression plan

Run every check in [spec 41 §5](41-interest-calcualtion-demand-calculation-day-end.md) plus the cases below on a disposable PostgreSQL copy. Capture branch-scoped before/after rows, coverage, account totals, demand components, office flags, schedule, vouchers, number sequences, staging, calendar and returned summary. For every close assert zero new interest or demand vouchers and unchanged voucher numbering. For failed closes compare the complete business state with the starting snapshot. These are proposed tests, not execution results.

| ID | Scenario | Expected result |
| --- | --- | --- |
| T01 | ₹10,000 at 10% for 30 days | Entries begin ₹3, ₹2, ₹3 and total ₹82. One cumulative run agrees. |
| T02 | ₹365 at 10% for five days, whole-rupee rounding | First four days record zero monetary interest with advancing coverage. Day five records ₹1. |
| T03 | ₹36,500 at 10% for 10 days then 12% for 10 days | ₹100 + ₹120 = ₹220. A retrospective correction posts only the approved difference. |
| T04 | Spec 41 repayment on 30 November | ₹290 already settled, ₹5 earned on ₹18,250, ₹5 demanded once, no duplicate ledger increase. |
| T05 | EMI ₹5,000 including ₹800 accrued, then repeat with ₹200 period interest collected | Principal ₹4,200 in both cases. Total ₹5,000 then ₹4,800. Prior arrears and penalties stay separate. |
| T06 | PI applications 0, 1, 2 and 3 before due, during grace and after default | No penalty for 0 or 1. Only eligible overdue principal for 2. Only 3 includes overdue unpaid ordinary interest. |
| T07 | Non-salary loan, zero-principal open loan, expired member, new loan and closed loan | All eligible accruals included once, stop dates honoured, only applicable salary lines generated. |
| T08 | Quarterly FD with daily earnings | No premature payment. One contractual release with no second earning. Later payment clears only the released amount. |
| T09 | Premature FD closure with interest already paid, CC at maturity and RD refund | Correct signed adjustment, excess recovery or remaining payment. No further accrual after closure. |
| T10 | Member deposit and RD with one missed monthly instalment | One contractual penalty for that period. Daily payable earnings remain separate from receivable penalty and contribution. |
| T11 | Preliminary issued twice for two offices with intervening deletion and stop changes | Each version reprints exactly, stopped members excluded, no stale active statuses, deleted versions inaccessible to recovery. |
| T12 | ₹500 sundry demand, ₹200 paid against ₹500 before close, remittance ₹500 | One ₹500 demand-only entry, balance ₹300 before and after close, recovery ₹300 debtor and ₹200 creditor if no other eligible head. |
| T13 | ₹500.37 saved on one debtor ledger, another ledger absent, duplicate active line injected separately | Exact paise preserved, no inferred second demand. Duplicate causes complete rollback. |
| T14 | No preliminary and no eligible lines, then repeat with missing scheme | Verified zero advances the schedule. Invalid configuration blocks close even on an ordinary day. |
| T15 | All lines stopped or inactive | Eligible ledger entries retained, salary and appropriation totals zero, excluded amount reconciled. |
| T16 | Previous office pending, inconsistent master flag, legacy manual final or skipped month | Each conflict names the office or period, leaves the open day and prior records intact. |
| T17 | 30 November close with 1 December holiday, then separate 5 December due fixture | November ends at 1 December exclusive. Four projected days in second case only. December actuals replace the estimate without increasing November earnings. |
| T18 | 31 March holiday, FD due 1 April, April salary demand and recovery | March earnings and annual schedule reconcile once. Demand master in March year, dated entries in April year, April report finds both, voucher in settlement year. |
| T19 | First production-equivalent close after migration with mixed legacy date conventions | Opening unpaid amounts retained and no gap or duplicate. Ambiguous dates stop cutover. |
| T20 | Two simultaneous closes, lost response followed by retry | One committed close and identical authorised completion result. One schedule and one final set where applicable. |
| T21 | Checker approval races close, then repeat with preliminary edit and cancellation | Writer committed first is reflected or forces fresh confirmation. Writer waiting behind close rechecks the day and cannot post to it. |
| T22 | Pending I or M, inconsistent staging, verified V and empty staging fixtures | Pending and inconsistent cases block. Verified rows included once. Empty staging still runs the complete applicable close. |
| T23 | Inject failure after interest, annual snapshot, preliminary deactivation, individual ledger writes and calendar update | Each failure restores the original state. Fresh confirmed retry completes once. |
| T24 | Cancel, Escape, stale preview, ordinary, month-end and March confirmation | Cancel is default, no mutation on dismissal, correct branch and dates, one applicable prompt, no Day Begin prompt. |
| T25 | Direct Admin post, final delete, expired-member alteration, preliminary appropriation and deleted-demand recovery | Denied without writes. Approved ordinary preliminary deletion remains available. |
| T26 | Employer pays old list after loan closure, debtor balance changes after Maker and nil office recovery | No loan reopening. Changed allocation returns for review. Positive save balances with both numbers and reprint. Nil save creates no monetary voucher. |
| T27 | Two ECS branches with overlapping local IDs, PCARDB and housing controls | No cross-branch changes. Existing non-ECS calculations, reports, closing and voucher behaviour unchanged. |
| T28 | Backdated recovery following later daily entries and a verified post-close rate correction | Recompute only affected differences. No duplicate collection, premature interest or rewrite of a closed schedule. |
| T29 | Same day repeated print, ledger enquiry, balance report and annual schedule reconciliation | Same earned, unpaid and due allocations across screens. Printing and previews leave all accounting data unchanged. |
| T30 | Representative full branch close with no changes, then a missing required mapping in one account | Record duration, lock wait, row counts and query plan against the agreed operating window. The mapping failure identifies the account and rolls back the entire branch close. |

**Release evidence.** Reference §1 and retain the scheme matrix, migration reconciliation, SQL review, build result, calculator fixtures, database rollback and concurrency evidence, UI checks and branch sign-off. Resolve every unexplained monetary difference before enabling the new path.

## 12. Worked examples for the approved decisions

These examples give expected outcomes for §11. Rates, grace periods and dates illustrate specific contracts. Use the applicable scheme settings for each account.

### A. Round the cumulative amount (T01–T04)

A ₹10,000 loan at 10% on a 365-day basis earns ₹2.739726… per day. Rounding each day independently would charge ₹90 in 30 days. Under decision A, each ledger entry is the change in the rounded cumulative amount.

| Day | Cumulative interest before whole-rupee rounding, displayed to paise | Rounded target | Daily entry |
| --- | ---: | ---: | ---: |
| 1 | ₹2.74 | ₹3 | ₹3 |
| 2 | ₹5.48 | ₹5 | ₹2 |
| 3 | ₹8.22 | ₹8 | ₹3 |
| 4 | ₹10.96 | ₹11 | ₹3 |
| 5 | ₹13.70 | ₹14 | ₹3 |
| 6 | ₹16.44 | ₹16 | ₹2 |
| 29 | ₹79.45 | ₹79 | ₹2 |
| 30 | ₹82.19 | ₹82 | ₹3 |

**Part repayment.** If ₹5,000 is repaid after day 15, use ₹10,000 for the first 15 days and ₹5,000 for the remaining 15 days. The two segments earn ₹41.095890… and ₹20.547945… respectively. Their unrounded sum is ₹61.643835… (₹61.64 displayed). The 30 daily entries total **₹62**. Keep full precision when adding segments, even if the displayed figures appear to add to ₹61.65.

### B. Separate earned, due and overdue interest (T06)

A ₹36,500 loan at 10% earns ₹10 per day. November interest falls due on 1 December 2026. Assume no grace period and overdue eligibility from the next day. The table shows balances at close before any payment.

| Date | Earned but not due | Due and unpaid | Of which overdue |
| --- | ---: | ---: | ---: |
| 10 Nov | ₹100 | ₹0 | ₹0 |
| 20 Nov | ₹200 | ₹0 | ₹0 |
| 30 Nov | ₹300 | ₹0 | ₹0 |
| 1 Dec | ₹10 | ₹300 | ₹0 |
| 2 Dec | ₹20 | ₹300 | ₹300 |
| 5 Dec | ₹50 | ₹300 | ₹300 |

The 1 December demand releases the ₹300 earned in November with ₹0 additional November interest. If the member pays ₹300 on 5 December, November ordinary interest clears and ₹50 of December earnings remains at close. The overdue column is already included in the due column.

For a separate penalty check on 20 November, assume ₹1,000 overdue principal and no overdue interest. Application 3 uses ₹1,000 as its base. The ₹200 accrued for November is ineligible. Application 2 also uses ₹1,000. Applications 0 and 1 charge no penalty.

### C. Preserve the EMI split (T05)

A member owes ₹1,00,000 principal and has a ₹5,000 EMI. The current period earned ₹800 ordinary interest, all recorded daily. With no principal advance, the principal instalment is ₹5,000 − ₹800 = **₹4,200**. Using only fresh interest calculated at close would demand ₹5,800.

| Independent scenario | Current principal | Unpaid current interest | Prior principal | Prior interest | Penalty | Salary demand |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| No prior collection or arrears | ₹4,200 | ₹800 | ₹0 | ₹0 | ₹0 | ₹5,000 |
| ₹200 current interest paid | ₹4,200 | ₹600 | ₹0 | ₹0 | ₹0 | ₹4,800 |
| Arrears and penalty, no current collection | ₹4,200 | ₹800 | ₹1,000 | ₹300 | ₹50 | ₹6,350 |

### D. Release deposit interest on contractual dates (T08–T10)

A ₹1,00,000 FD opened on 1 April 2026 at 8% pays ₹2,000 for its first quarter on 1 July. The example apportions the quarter equally across months for illustration. Actual daily calculations follow the contract. The table isolates the first quarter.

| Date | First-quarter earnings still unpaid | Available for payment |
| --- | ---: | ---: |
| 30 Apr | ₹667 | ₹0 |
| 31 May | ₹1,333 | ₹0 |
| 30 Jun | ₹2,000 | ₹0 |
| 1 Jul before payment | ₹2,000 | ₹2,000 |
| 1 Jul after payment | ₹0 | ₹0 |

On 31 May the payment screen shows the next due date as 1 July. Release on 1 July earns no additional first-quarter interest.

- **Premature closure.** If ₹1,333 has accrued and the closure entitlement is ₹1,000, record a linked −₹333 adjustment. With no earlier payment, settle ₹1,000.
- **Excess already paid.** If ₹2,000 was paid and revised entitlement is ₹1,600, recover ₹400 through the approved mapping.
- **RD.** A ₹1,000 instalment and ₹20 missed-instalment penalty produce a ₹1,020 salary deduction. The ₹150 earned in favour of the member remains payable under the RD contract. Do not offset it against the instalment.

### E. Preserve the debtor demand and cap collections (T12–T13)

On 24 November 2026 the society saves a ₹500 debtor demand and sends it on 25 November. A direct ₹200 receipt on 28 November reduces outstanding to ₹300. At the 30 November close, post the following demand entry dated 1 December.

| Event | Payment | Receipt | Demand | Debtor outstanding |
| --- | ---: | ---: | ---: | ---: |
| Original advance | ₹500 | ₹0 | ₹0 | ₹500 |
| Direct receipt | ₹0 | ₹200 | ₹0 | ₹300 |
| Final salary demand | ₹0 | ₹0 | ₹500 | ₹300 |

Assume no other eligible recovery heads. Each row below starts from the same ₹300 outstanding.

| Employer remittance | Debtor recovery | Suspense creditor | Debtor outstanding after recovery |
| ---: | ---: | ---: | ---: |
| ₹100 | ₹100 | ₹0 | ₹200 |
| ₹250 | ₹250 | ₹0 | ₹50 |
| ₹300 | ₹300 | ₹0 | ₹0 |
| ₹400 | ₹300 | ₹100 | ₹0 |
| ₹500 | ₹300 | ₹200 | ₹0 |

Recheck at Checker approval. If another direct receipt changes the cap after Maker appropriation, return the changed allocation for review.

### F. Close March and post April demand (T18)

The 31 March 2027 close calculates a demand due 1 April. March loan interest ₹800 + April principal ₹4,200 + member deposit ₹1,000 + RD ₹500 = **₹6,500**. The employer remits on 10 April.

| Record | Effective date | Financial year |
| --- | --- | --- |
| Loan and deposit earnings through March, annual schedule | 31 Mar 2027 | 2026–27 |
| Demand master, details and office tracking | 31 Mar 2027 | 2026–27 |
| Loan, deposit, RD and any sundry demand ledger entries | 1 Apr 2027 | 2027–28 |
| Actual recovery voucher | 10 Apr 2027 | 2027–28 |

April recovery must find the March-created master. Its ₹800 interest component references the March earning once. If 31 March is a holiday and 30 March is the last working day, use 30 March as the calculation and business date, cover through 31 March and keep 1 April as the exclusive cutoff and demand date. Exclude future demand rows from March closing balances. Verify the new year exists before replacing the preliminary calculation.

### G. Protect the close and preserve issued lists (T11, T16, T21–T26)

**G1. Pending transactions.** On 30 November a ₹10,000 loan receipt and ₹1,000 RD receipt are verified. A ₹1,00,000 loan disbursement and ₹50,000 FD closure await Checker approval. After Continue, show both pending transactions with identifiers and amounts. Leave the date open and all close data unchanged. Once both are approved or properly rejected, require fresh confirmation and include each verified transaction once. A saved preliminary list alone does not block close. Incomplete prior salary recovery blocks month-end.

**G2. Correction.** Final demand 105 covers 500 members and totals ₹25,00,000 due 1 December. On 3 December an operator identifies a ₹500 error on one loan. Reject ordinary deletion of the final set. Preserve all 500 original lines, assess the affected loan and its later transactions, and apply only an authorised linked correction under §10. The same protection applies to expired-member actions.

**G3. Issued versions.** In a separate example, the society holds three versions for the same period.

| Date in 2026 | Calculation ID | Amount | History |
| --- | ---: | ---: | --- |
| 24 Nov | 101 | ₹24,50,000 | Sent to employer |
| 26 Nov | 102 | ₹24,75,000 | Revised list sent |
| 30 Nov | 103 | ₹24,60,000 | Final demand |

If the employer remits ₹24,50,000, the office can reprint version 101 to explain the amount. Appropriate against 103 only. The aggregate difference is ₹10,000 below final demand. Resolve differences at member and head level under the recovery rules.

### H. Reconcile a later due date (T17)

A ₹36,500 loan earns ₹10 per day at 10%. Interest starts on 1 November 2026 and demand falls due on 5 December. The salary list shows **₹340**, split into ₹300 earned through 30 November and ₹40 estimated for 1–4 December. November's ledger records ₹300. The estimate contributes nothing to earned coverage.

The member repays half the principal effective 2 December.

| Date | Principal in force | Actual interest |
| --- | ---: | ---: |
| 1 Dec | ₹36,500 | ₹10 |
| 2 Dec | ₹18,250 | ₹5 |
| 3 Dec | ₹18,250 | ₹5 |
| 4 Dec | ₹18,250 | ₹5 |

Actual December earnings through 4 December total ₹25. With no earlier interest collection, the eligible amount is ₹300 + ₹25 = **₹325**. If the employer remits ₹340, allocate the remaining ₹15 under the existing recovery priority and credit any true excess to the mapped creditor. Preserve the original list and final demand. For a 1 December due date the projection is zero, even on a holiday.

### Voucher treatment across all eight decisions

| Activity | Account ledger treatment | Books of accounts voucher |
| --- | --- | --- |
| Daily, month-end and annual interest | Record each earned difference once. Annual reconciliation adds no second charge. | None |
| Preliminary demand | Save demand records only. | None |
| Final demand, including sundry debtors | Post eligible demand rows with no cash movement. | None |
| Actual positive salary recovery or interest payment | Record the verified settlement. | Existing settlement voucher rules apply. |

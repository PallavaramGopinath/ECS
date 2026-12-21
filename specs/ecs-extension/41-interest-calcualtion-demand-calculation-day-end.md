# 41 — ECS interest and salary demand at Day End

**Draft for review · 20 December 2026 · ECS societies only**

**At every Day End, calculate all interest payable and receivable and save it in the respective account ledgers. No voucher shall be passed for these entries.** Calculate and post the final salary demand only at month-end. Financial year-end is also a month-end, so both calculations run once during that close.

| Day End | Interest payable and receivable | Salary demand |
| --- | --- | --- |
| Ordinary business day | Calculate and save both in each eligible account’s ledger. | Leave any preliminary demand unchanged. |
| Last working day of the month | Calculate and save both through month-end. | Recalculate loans, deposits and RD instalments. Carry forward any saved sundry debtor demand. Post once. |
| Last working day of the financial year | Calculate and save both through 31 March and reconcile the closing year's figures. | Apply the March month-end rule once, including the demand due in April. |

During the last week, the society can still calculate a preliminary demand, save it and send each pay office its salary deduction list. Members can then repay a loan, take a new loan or close an account. At month-end, Day End replaces the preliminary demand and recalculates loan, deposit and recurring deposit (RD) amounts from closing balances.

**Do not calculate sundry debtor demand at month-end, including financial year-end.** Carry forward the saved preliminary sundry debtor amount and record it in `mem_trn.Demand_Amt` without changing the outstanding balance. No voucher shall be passed for this entry.

## 1. What the operator can do

| When | Action | Result |
| --- | --- | --- |
| Before month-end close | **Calculate** and **Save calculation** | Preview the scheduled demand and save it as **Preliminary**. No account balance or interest calculation date changes. |
| Before month-end close | **Delete calculated demand** and calculate again | Repeat as often as needed, including after sending a list. Keep at most one active preliminary demand for the branch and due date. |
| During the last week | **Demand reports → Demand list for recovery** | Print or export the saved preliminary list separately for each pay office and send it for salary deduction. |
| Every Day End | **Continue** after confirming the close | Save all calculated interest in the respective account ledgers without passing a voucher. At month-end, including financial year-end, also replace any preliminary demand and post the final figures before closing the day. |
| After close | View the **Final** demand and process recovery | Use the final demand for appropriation. Record the amount actually remitted by the employer through the existing Maker and Checker process. |

The last week is the usual dispatch period. There is no fixed starting date or limit on recalculations. Show the branch, pay office, calculation date, due date, member identifiers, deductions by head and total on each preliminary list. Exclude stopped members from the list. Label it **Preliminary salary demand** and include the calculation ID so the office can distinguish two lists issued on the same day. Recalculation does not automatically send a replacement list.

### Prevent premature posting

- Save preliminary figures in `mem_demand_master` and `mem_demand` with `IsDemandUpdated = false`. Existing `mem_demand_status` rows are office tracking only. Leave appropriation and recovery flags clear. Deletion marks the master deleted and deactivates its details and office rows together.
- Calculating, saving, deleting, printing or exporting a preliminary demand must never write to `loan_trn`, `deposit_trn`, `mem_trn`, `termdeposit_trn`, other account ledgers or voucher tables. A saved calculation must not block ordinary member transactions.
- Remove **Post to ledgers** from Demand Calculation. Refuse direct calls to `api/ecsdemand/Post/{id}`, including Admin requests and requests on the last working day. Only the server's month-end close can initiate posting. Remove instructions elsewhere that tell users to post manually.
- Keep preliminary lists available independently of Recovery Appropriation. Prevent appropriation or recovery against a preliminary or deleted demand. **Delete calculated demand** applies only to preliminary records. Protect final postings against ordinary deletion or reversal through the page and API.

## 2. Day End confirmation

Use the open business date and holiday calendar for the authenticated branch. Month-end means the **last working day of the month**, even if the last calendar day is a holiday. Day Begin opens the day as usual, with no month-end prompt, calculation or posting.

Show **one confirmation at Day End only**, before making any changes. Display the branch and business date. Offer **Continue** and **Cancel**, with Cancel selected by default. Closing the dialog has the same effect as Cancel.

**Ordinary Day End**

> Are there any pending transactions? Day End will calculate all interest payable and receivable and save it in the relevant account ledgers without passing a voucher. Do you want to continue with Day End?

**Month-end Day End, including financial year-end** (use the actual demand due date)

> Are there any pending transactions? Day End will calculate all interest payable and receivable and save it in the relevant account ledgers without passing a voucher. It will replace the preliminary demand for 01-12-2026, recalculate loan and deposit amounts, carry forward any saved sundry debtor demand and post the final demand to the relevant ledgers. Do you want to continue with Day End?

If no preliminary demand exists at month-end, say that Day End will calculate and post the loan and deposit demand. Omit the references to replacement and carry-forward. At financial year-end, identify the closing financial year in the same dialog. **Cancel stops Day End completely.** Leave the business date open, with staging, interest, demand, balances and ledgers unchanged. A later attempt requires fresh confirmation. Continue starts the checks below.

## 3. Day End processing

Run within the existing branch lock and **one Day End database transaction**, including on days with no staging entries. Use the authenticated operator, `BrCode`, open business date and closing financial year. Recheck the day under the lock and prevent concurrent account postings or demand changes from invalidating the closing balances.

1. **Verify the close.** Check the open date, financial year and calendar through month-end. Show any unfinished Maker or Checker transactions that affect the balances. The proposed safeguard is to require their resolution before closing. Confirmation never approves a pending transaction.
2. **Calculate and save all interest payable and receivable at every close.** Apply §4 to all eligible accounts, including those outside salary demand. Include the day's verified receipts, disbursements and closures. Save each account’s interest in its ledger without passing a voucher. Reconcile the saved amounts to the separate payable and receivable totals before proceeding. At financial year-end, reconcile both interest totals through 31 March and save the annual deposit schedule in the closing year. On an ordinary day, go directly to step 6.
3. **Identify the month-end demand.** On the last working day, resolve the scheduled due date in the following month from the previous final demand. For a first demand, use the first of the next month. A preliminary demand for the target period must not advance the schedule by another month. Check that earlier demands are posted and their recoveries saved for every office.
4. **Replace the preliminary calculation.** Before deactivating the preliminary demand, retain its active sundry debtor lines for the same branch and due date, identified by member and debtor ledger. Deactivate the unposted master, details and office statuses together. Preserve the stop list and previous periods. If there is no active preliminary demand, proceed without sundry debtor lines.
5. **Calculate and post the final demand.** Recalculate eligible loan, deposit and RD lines from closing balances. Include each saved sundry debtor line once under §4. Skip the sundry debtor calculation entirely. Read the outstanding interest from the ledger entries saved in step 2 and earlier periods. Include each amount due for recovery once, without charging the same period again. Save the final master, details and one active status per pay office. Use the final `Demand_Id` for the demand details and account entries that support this field. Reconcile the amounts by account and head before marking `IsDemandUpdated = true`. Keep recovery pending. A verified empty calculation should report zero demand and create no fictitious entries.
6. **Complete the close.** Save closing balances, finish staging history and mark the day closed. Commit once. Report the closing date and separate totals for interest payable and receivable every day. At month-end, also report the final demand ID and due date, member and office counts, and total for recovery. Distinguish stopped amounts from the total sent for deduction.

Steps 3–5 apply only at month-end, including financial year-end. Any interest calculation or posting error must **stop the close** on any day. At month-end, missing required mappings, an unresolved previous demand, incomplete prior recovery, conflicting records or a demand calculation error must also stop the close. Identify the affected office, account or period. Roll back all changes, including interest entries, any annual schedule and preliminary deletion, and leave the day open.

After success, a repeated or concurrent request must return the completed status without duplicating entries. If a legacy manual posting already exists for the target period while the day is open, stop for reconciliation. Never automatically delete it or count it as a successful fresh calculation.

## 4. Interest and ledger treatment

### Daily interest entries, including month-end and financial year-end

At every Day End, calculate interest payable to members and interest receivable by the society through the closing date. Include accrued interest even when payment or recovery falls due later. Apply each product's rates, calculation method, rounding, maturity and closure rules. Keep accrued amounts separate from amounts due for payment or recovery. Record only the additional interest for periods still uncovered. Previously calculated unpaid amounts remain outstanding until settled.

Save the interest amount and the period covered in each account’s ledger under the branch business date and financial year. Keep receipt and payment amounts zero. When accrued interest becomes due, count the amount already recorded towards the contractual due. Never add it to the outstanding balance a second time.

**No voucher shall be passed for Day End interest.** This applies to ordinary, month-end and financial year-end closes. Use the branch zero voucher ID where a ledger requires `Voc_Id`. Do not allocate a voucher number, create a `fin_voucher` header or `fin_voucher_trn` lines, or pass a separate general-ledger provision voucher. Actual payments and recoveries follow their existing voucher rules when settled.

For day-based calculations, include the closing day by using the following calendar day as the exclusive cutoff. At month-end, cover through the last calendar day even when the branch closes earlier for holidays. At financial year-end, use **1 April** as the exclusive cutoff for **31 March**. Keep the result in the closing financial year. Reconcile the daily figures for the year without adding the year's interest again. The next calculation starts from the first uncovered date.

Daily calculation extends the timing in [spec 36, §15](36-deposit-interest-calculation.md). The annual deposit schedule remains a year-end record. Daily calculation leaves contractual payment dates and the salary demand schedule unchanged.

| Account | What Day End records |
| --- | --- |
| Fixed deposits and cash certificates | Save daily accrued interest in `termdeposit_trn`. Retain the actual applied date for contractual dues. Interest remains unpaid until settlement. |
| Recurring deposits (RDs) | Save daily interest payable under the contract in `termdeposit_trn`. Preserve maturity and refund rules. Keep interest owed to the depositor separate from instalments and penalties owed by the member. |
| All eligible loans | Save daily ordinary and applicable penal interest receivable in `loan_trn`, including for loans outside salary demand. Respect rate changes, earlier interest stops and amounts already covered by receipts. |
| Member deposits and other interest-bearing accounts | Save daily interest and applicable penalties in `deposit_trn` for member deposits and in the corresponding account ledger for other products. |

### Final salary demand at month-end only

| Account | What the final demand records |
| --- | --- |
| Salary loans | Include current principal and outstanding interest and penalties due for recovery. On the `loan_trn` demand row (`Trn_Status = 'D'`), record only interest and penalties still unrecorded in the loan ledger. Stamp `IntCalc_Date` even for zero interest on a posted row. Stamp `PICalc_Date` only where penal interest applies. |
| Member deposits and RD instalments | Post eligible contributions to `deposit_trn` and RD demand to `termdeposit_trn`. Include applicable penalties without posting any already recorded. Keep receipt and payment amounts zero. |
| Sundry debtors | Carry forward the saved amount unchanged and write one demand-only entry in `mem_trn` for each member and debtor ledger with a positive saved demand. |

### Sundry debtor demand in the member ledger

1. Use the active preliminary `mem_demand` line with `Demand_Type = 'S'` for the same branch, due date, member and `Debtor_Led_Id`. Copy its saved `Debtor_Total` into the final demand and `mem_trn.Demand_Amt`. Count it once in the demand total. Never derive the amount from the closing debtor balance or a previously deleted calculation.
2. If no amount was saved for that member and ledger, omit the sundry debtor line and the corresponding `mem_trn` entry. Continue processing the remaining demand heads.
3. Set `Mem_Id` and `Led_Id` to the corresponding member and debtor ledger. Set `Pmt_Amt = 0` and `Rpt_Amt = 0`. Keep `Demand_Amt` out of outstanding balance calculations. The balance immediately before and after this entry must be identical.
4. Use the branch zero voucher ID. Create no voucher header, voucher lines or voucher number. Record any subsequent actual recovery separately under the existing recovery rules.

The current [member transaction model](../../Infin8.Coapp.Models/Mem_Trn.cs) defines `Demand_Amt` as an integer. Preserve the exact saved amount. If a demand includes paise, the field must support that precision before implementation. Do not silently round or truncate it.

### Rules for all demand heads

Carry arrears into the demand total only once. Retain the existing treatment of stopped and inactive members. Their eligible account entries remain in the ledgers while their lines are excluded from salary deduction and appropriation. Exclude closed loans and include eligible new loans. An open loan with zero principal can still have unpaid interest or penalties.

Use the closing business date as `DemandCalculationDate`. Preserve the scheduled `DemandDate` for demand entries and the loan calculator's exclusive cutoff. For a close on **30-11-2026** and demand due **01-12-2026**, loan interest includes 30 November. A holiday on 1 December does not move the cutoff to the reopening date. If the agreed due date differs from the first, use the actual demand schedule and distinguish any next-month interest from the closing month's earnings.

Demand entries use the branch zero voucher ID. No salary receipt, deposit payment or cash movement occurs at close. When the employer remits, the Maker appropriates the actual collection against the final demand and the Checker saves the office recovery under [spec 34](34-recovery-appropriation-books-of-accounts.md). Apply the existing shortfall and excess rules. Preserve both voucher numbers and provide the existing printable copies and read-only reprint after a positive save.

## 5. Worked example and acceptance checks

On 24 November the society sends a projected interest deduction of **₹300** for a loan of ₹36,500 at 10% on a 365-day basis. On 30 November the member pays ₹290 interest through 29 November and repays half the principal. Only ₹18,250 remains for the last day. Day End calculates **₹5** for 30 November (₹18,250 × 10% ÷ 365) and saves it in `loan_trn` without a voucher. The demand due 1 December includes this ₹5 for recovery without adding a second ₹5 to the loan ledger. The employer's original list remains evidence of what was requested. Any difference in the remittance is handled at recovery.

| Check | Expected result |
| --- | --- |
| Close two ordinary business days with a deposit, a salary loan and a loan outside salary demand | Each account ledger shows the daily interest once. The entries reconcile to the payable and receivable totals. No demand is calculated, replaced or posted by either close. |
| Inspect an ordinary, month-end and financial year-end close | Interest is saved in the relevant account ledgers at each close. No voucher header, lines or number are created for interest. |
| Fail while saving one account’s interest and retry | The failed close leaves the day open and rolls back all its interest entries. A successful retry saves each amount once. |
| Close an ordinary day with no transactions and a saved preliminary demand | Daily interest is saved in the ledgers. The preliminary figures and office statuses remain unchanged. |
| Calculate, save, export, delete and repeat for two offices | Each list contains only that office. No ledger, voucher or interest date changes. No duplicate active office status. |
| Try manual posting from the page or directly through the API | No manual path can post, including on month-end morning. |
| Open the last working day and later select Day End | Day Begin shows no month-end prompt. Day End shows one confirmation covering pending transactions, interest and final demand posting. |
| Cancel ordinary or month-end Day End | The day remains open. No close runs. A later close requires fresh confirmation. |
| Repay, close one loan and disburse another after dispatch | The final loan lines reflect the new balances. The old calculation is inactive. |
| Save a ₹500 sundry debtor demand, then receive ₹200 against a ₹500 balance before month-end | The final demand retains ₹500. One `mem_trn` row has `Demand_Amt = 500`, zero payment and zero receipt. The outstanding balance stays ₹300. No voucher is passed for the demand. |
| Close with a debtor balance but no active preliminary sundry debtor line | No sundry debtor demand is calculated and no demand entry is written to `mem_trn`. Other heads still run. |
| Retry month-end or financial year-end with saved sundry debtor lines | Each member and ledger has one demand entry for the period. No duplicate amount, balance change or voucher results. |
| An employer remits the preliminary amount after a loan was closed | Match the remittance to the final demand. Handle excess through recovery without reopening the loan or restoring the preliminary demand. |
| Run month-end without a preliminary demand or without staging activity | The calculation still runs. A genuine zero result is distinguishable from a failed calculation. |
| Fail after replacing the preliminary demand, then retry | Rollback restores the preliminary demand and all prior balances. Retry creates exactly one final set of entries. |
| Close the financial year with a holiday on 31 March and an FD due 1 April | Both interest totals cover 31 March in the closing year. Save one annual deposit schedule and post one final salary demand for April. Record the FD due amount once when eligible. |
| Retry a completed financial year-end, then close the first working day of April | No duplicate interest, annual schedule or demand. April interest starts after the March cutoff. |
| Compare two branches and a non-ECS society | The close affects only the authenticated ECS branch. PCARDB and housing society processing remain unchanged. |

## 6. Relationship to earlier specifications

For sundry debtors, §4 replaces the month-end balance calculation and the rule in [spec 12, §§4.5 and 5](12-ecs-demand-calculation.md) that sundry debtor lines produce no ledger entry. The preliminary calculation remains available for the pay-office list.

This proposal replaces the manual posting and calculation-only Day End behaviour in [spec 12](12-ecs-demand-calculation.md). It draws on the two runs in [spec 12a](12a-ecs-demand-calculation.md), the date examples in [spec 40](40-day-end-day-begin-interest.md) and the [recovery rules](13a-ecs-recovery-appropriation-modifications.md). The existing [Day End handler](../../Infin8.Coapp.BusinessLogic/Concrete/CalendarHandler.cs) runs deposit interest at step 5 and [demand calculation](../../Infin8.Coapp.BusinessLogic/Concrete/EcsDemandHandler.cs) at step 7, before closing balances. The proposed replacement and posting belong in that same transaction.

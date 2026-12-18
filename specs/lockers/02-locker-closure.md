# Locker closure (acc 57)

Closing a locker allotment refunds its deposit with interest, recovers any rent still due, and frees the locker. It
is a Member Transaction component, like the ECS RD refund. The Maker initiates it, and approval posts it. Nothing
changes until the Checker approves.

- **Component:** `Components/Locker/LockerClosure.razor` (Maker). `account_transactions` acc 57 has
  `acc_type 'C'`, so it appears under both receipts and payments. Its `component_name` is `LockerClosure`. It has
  no view component (§9).
- **Preview:** `GET api/Locker/ClosureBalances/{memId}` (`LockerController`, `[Authorize]`) →
  `LockerClosuresHandler.GetClosureBalancesAsync`. Branch and closure date come from the claims (`BrCode`,
  `CurrentDate`), never from the URL.
- **Approval:** `TransactionsHandler.BuildAccountEntriesAsync` `case 57` → `LockerClosuresHandler.BuildPostingAsync`,
  inside `SaveTransaction`'s transaction.
- **Rules:** `Utility/LockerClosureCalculator.cs`. It is pure and has no DB access. The WASM component, the
  preview and the approval recheck all use it, so they cannot disagree.

## 1. Flow

1. The Maker picks a member on Member Transaction (`/member-transactions`), then acc 57. The component lists the
   member's `Active` allotments in the branch with their figures (§3). A line that cannot close shows its reason
   (`Block`) and cannot be picked.
2. **Initiate** posts one `staging_details` line (§4) through `api/Staging/AddStaging`. The page reloads its lines
   from staging, as RD refund does.
3. The Maker submits the voucher, and the Checker approves it in Checkerboard (`api/Staging/ApproveStaging`).
   Approval recomputes everything and refuses on any change (§5.1). The message comes back as the 400 body, which
   Checkerboard shows in an alert.

## 2. Staged data

`Dto/LockerClosureDto.cs` holds `CustomerId`, `AccountId`, `CashOrAdjustment`, member no and name,
`TransactionDate`, `AllotmentId`, `LockerId`, `LockerNumber`, `DepositId`, `DepositNo`, `DepositRefundAmount`,
`InterestDays`, `InterestEarned`, `InterestPayable`, `RentDue`, `NetAmount`, `Remarks` (≤ 500 characters), `BrCode`,
`Created_By` and `YrId`. One allotment goes on each line. The old fields (`ReceiptOrPayment`, `RentReceivable`,
`RentReceived`, `InterestCalculated*`, `InterestPaid`) are gone: nothing ever approved them.

## 3. Figures

The closure date is the business day. The inputs are read live:

| Input | Source |
|---|---|
| Allotment, locker, size | `locker_allotments` (`Active`, branch) ⋈ `lockers` ⋈ `locker_size_master` |
| Deposit | the allotment's `td_id` → `termdeposit_master`, with value date and `RateOfInterest` |
| Received / paid / interest calculated / interest paid | Σ of valid `termdeposit_trn` rows of that TD (`TD_Delete` false, `Voc_Status` `V`) |
| Rent receivable / received | Σ of `locker_rent_adjustments` rows of the allotment |

### 3.1 Deposit refund

The refund is `received − paid`. An allotment with no deposit (`td_id` 0 or null) has refund, interest and days of 0.

### 3.2 Interest

- **Days:** from the deposit's value date to the closure date. Never negative.
- **Earned:** `refund × ROI × days / 36500`, worked in `decimal` and rounded **once** to a rupee, `AwayFromZero`.
  The ROI is the TD's rate, which case 55 copies from the allotment.
- **To calculate:** `earned − Σ interest calculated before`. This is the TD trn row's `InterestCalculatedAmount`,
  so the TD's calculated interest ends equal to what was earned. It also reconciles any earlier calculation rows
  (§9.6).
- **Payable:** `max(0, earned − Σ interest paid before)`.

### 3.3 Rent due and net

- **Rent due:** `max(0, Σ receivable − Σ received)`.
- **Net:** `refund + interest payable − rent due`. A positive net is paid to the member. A negative net is the
  shortfall the member pays.

### 3.4 Blocks

A line cannot close when any of these holds:

- Its TD is not in the branch, is deleted, is already closed, is under lien, or belongs to another member.
- More has been paid out of the deposit than was received.
- The closure date is before the allotment date.
- A closure of the same allotment is pending (§6).
- Any rent receipt (acc 56) of the allotment is pending (§6).
- The member has a `Closed` allotment of this locker already, but only on a database that still has the old unique
  key (§9.3).

## 4. Staging line

`LineAmounts(net)`: a net ≥ 0 is a payment of `net`; a negative net is a receipt of `−net`. The cash or adjustment
columns follow the voucher's mode. The staged JSON carries every figure of §3, so approval can compare them.

## 5. Approval

### 5.1 Recheck

The approval is refused with an `EcsRecoveryException` (the Checker sees the message) when:

- The data is missing, unreadable, or has no allotment or member.
- The closure's member is not the line's member, or its date is not the voucher's date.
- The same allotment appears twice in one voucher (`closedAllotments` in `BuildAccountEntriesAsync`).
- The allotment is no longer `Active` for the member, or a block of §3.4 applies now. The line being approved is
  left out of the pending-closure lock.
- Any staged figure differs from the recomputed one. The message names the first: deposit, refund, days, earned,
  payable, rent due or net.
- The line's receipt or payment is not `LineAmounts(net)`.
- A ledger is missing: the scheme's `Led_Id` / `IntLed_Id`, or `locker_settings.rent_ledger_id` when rent is due.

### 5.2 Writes

All of these only change the tracker. `SaveTransaction` saves and commits once.

- **TD:** `AccountClosed = true`, plus one `termdeposit_trn` row dated the closure date:
  - `InterestCalculatedAmount` = to calculate
  - `InterestPaidAmount` = payable
  - `DepositPaidAmount` = refund
  - `InterestAppliedDate` and `LastPaymentDate` = the closure date
  - `Voc_Id`, `Voc_Status` `V`

  The row goes into `SaveTransaction`'s TD trn list, which assigns its id and serial number.
- **Allotment:** `Status = 'Closed'`, `Closure_Date` = the date, `Refund_Amount = max(0, net)`.
- **`locker_closures`** gets one row: `Final_Interest_Calc_Upto` = the date, `Total_Interest_Earned`,
  `Pending_Rent_Deducted` = rent due, `Deposit_Returned` = refund, and `Remarks`. It is added by
  `AddLockerClosureAsync`, which does not save; the id is max(DB, tracker) + 1, seeded `brCode + 0000000`.
- **Rent recovered:** when rent is due, one `locker_rent_adjustments` row (receivable 0, received = rent due,
  `Voc_Id`). `AddLockerRentAdjustment` now also looks at the tracker for its id, so two rows in one voucher do not
  collide.
- **Locker:** `Status = 'Vacant'`, unless another `Active` allotment of the locker exists.

The old `LockerClosuresRepository.CloseLockerAllotment` saved on its own and was reached only from the
`api/Locker/CloseLockerAllotment` endpoint. Both are removed rather than fixed, because nothing else used them.

### 5.3 Voucher lines

The narration is `"{memNo} {name} Locker Closure Locker No {n}"` and the description is `"Locker {n}"`.

| Head | Ledger | Column |
|---|---|---|
| Deposit refund | scheme `Led_Id` | payment (debit) |
| Interest payable | scheme `IntLed_Id` | payment (debit) |
| Rent due | `locker_settings.rent_ledger_id` | receipt (credit) |

- **Adjustment voucher:** every line is type 2. The voucher's other lines balance it.
- **Cash voucher:** the rent is met by an adjustment split, from the interest first and then from the deposit. Any
  rent still uncovered is a cash receipt. The type-1 lines therefore net to the staged cash amount, as in RD refund.
- After building the lines, the handler checks once more that they net to the closure's net.

## 6. Locks

- A pending (`I`/`M` on detail and master) acc 57 line blocks another closure of the same allotment.
- A pending acc 56 rent receipt of the allotment blocks its closure.
- `case 56` now refuses a rent receipt whose allotment is no longer `Active`, so a receipt staged before the closure
  cannot be posted after it.

## 7. Available lockers

`LockersRepository.GetAvailableLockerList` lists a branch locker only when:

- its status is `Vacant`,
- it has no `Active` allotment, and
- `LockersHandler.GetAvailableLockerList` finds no pending acc 55 line for it (`GetPendingLockerIdsAsync`, from
  spec 01).

The size join also carries the branch now.

## 8. Other changes

- `/locker-allotment`'s **Close** button no longer opens its own modal, which posted directly. It tells the user to
  close through Member Transactions → Locker Closure.
- `LockerRentAdjustmentsHandler.GetLockerClosureBalanceListAsync` and its route are removed. The preview replaces
  them.
- `Member_Transaction.razor`: acc 57 is in the payment-accounts switch. `LockerClosureInitiate` reloads from
  staging.

## 9. Departures and open items

1. **ECS databases cannot allot yet.** *Addressed by spec 03 (`03-ecs-locker-setup.md`): allotment now uses the
   branch's own locker scheme, and `03-ecs-locker-setup.sql` creates the ledgers, schemes and settings.* `ECS` and `ecs_test` have no TD scheme 60001 (hard-coded in `case 55`) and
   no locker ledgers. `locker_settings` for 11005 points at rent ledger `110050000436`, which does not exist in
   `fin_ledger`. Acc 55 approval therefore fails there, and so nothing reaches closure. This is a data-setup task:
   per database, create the deposit, interest and rent ledgers and the 60001 scheme. `termdeposit_schemes` is keyed
   by `tdscheme_id` alone, so it holds one locker scheme per database. For that reason
   `GetSchemeLedgersAsync` is not branch-filtered.
2. **No rent accrual exists.** `case 55` writes receivable = received, and nothing raises a later receivable
   (`next_rent_due_date` is never read). Rent due is therefore 0 unless rent rows are added by some other means.
   The closure handles it when they are.
3. **One closure per member and locker: fixed by `04-locker-reclosure.sql`.** The original key
   `UNIQUE (customer_id, locker_id, status)` (`locker_allotments_customer_id_locker_id_status_key`) allows only one
   `Closed` row per pair, so a member who closed a locker, took it again and closes it again could not be saved. It
   also never stopped two members holding one locker at once.
   - **The script:** `specs/lockers/04-locker-reclosure.sql` drops that key and adds
     `locker_allotments_one_active`, a unique index on `locker_id` where `status = 'Active'`. Closed rows are then
     unlimited, and a locker has at most one Active allotment. It refuses, changing nothing, if a locker has two
     Active allotments already (none did on 18 December 2026). It is idempotent and safe on PCARDB.
   - **Code without the script:** the code works with either rule. While the old key exists
     (`LockerClosuresRepository.OneClosedAllotmentRuleAppliesAsync` reads `pg_constraint`; once it is seen gone the
     lookup stops), the preview still blocks a second closure with a message naming the script. Without it, the
     block is skipped.
   - **Applied:** `ecs_test`. Not yet: `ECS`, `ecs_test2`, `PNP_DB` and the other copies.
4. **No open-business-day check.** Like the other non-ECS cases, approval checks only that the closure date equals
   the voucher date.
5. **No view component.** Checkerboard shows only the line amounts for acc 57.
6. **Older interest rows.** The old FD interest path gives −deposit for a locker TD (maturity amount 0), and Day
   End's FD interest can write such a row on PCARDB. The closure posts `earned − Σ calculated`, which reconciles them.
7. **Rows with a null `td_id` or `voc_id`.** The preview reads them safely, but `GetAllotmentAsync` loads the entity
   tracked, and the entity's `decimal` columns cannot hold null. Approval then fails with the generic message.
   `PNP_DB` has such rows; fix the data, or make those properties nullable.
8. **Double allotment.** `case 55` still does not check that the locker is `Vacant`. It now refuses an allotment
   when the locker already has an `Active` allotment (*Locker N already has an active allotment*). After
   `04-locker-reclosure.sql`, the `locker_allotments_one_active` index enforces the same rule in the database. Two
   lines for one locker in the **same** voucher pass the check and are stopped only by the index, which fails with the
   generic message.
9. **A net of 0** (no deposit and no rent due) stages a zero line. This was not tested.
10. `Rent_Adjusted_From_Interest` is left 0 on the recovery row, as `case 55` and `case 56` leave it. Nothing reads it.
11. TDs made by `case 55` have an empty `TD_No` (seen in testing). This predates this change; the deposit number
    shows blank.

## 10. Local verification (18 December 2026)

Run on a separate host (port 5291) against `ecs_test`, branch 11005, business day 23-10-2026. A throwaway Admin
user drove it through the same API calls the pages make. The login page's captcha was not driven, so neither the
component nor Checkerboard was rendered in a browser.

Fixtures, all removed afterwards: ledgers `110050000434`–`436` and scheme 60001.

- **Available list:** lockers 104 and 105 were listed. Staging an acc 55 allotment of 104 (deposit ₹1,50,000 at
  6%, rent ₹15,000, cash) hid 104. Approval gave voucher CR/18, TD `110050000012` and an `Active` allotment, and
  104 became `Allotted`.
- **Preview:** with the TD and allotment backdated to 23-04-2026, it showed 183 days and interest ₹4,512
  (`150000 × 6 × 183 / 36500 = 4512.33`), net ₹1,54,512.
- **Pending lock:** the staged acc 57 line made the preview show *Locker 104 is already in a closure awaiting
  approval*.
- **Refusal:** a rent row (receivable ₹15,000) was added after the line was submitted. Approval returned 400:
  *Locker 104: the rent due has changed since this closure was initiated. Reject it and re-initiate.* Nothing was
  written. The line was then rejected.
- **Approval:** re-staged at net ₹1,39,512, cash. Voucher VR/238:

  | Ledger | Receipt | Payment | Type |
  |---|---|---|---|
  | Cash | | 1,39,512 | 1 |
  | Locker Deposit | | 1,39,512 | 1 |
  | Locker Deposit | | 10,488 | 2 |
  | Interest Paid on Locker Deposit | | 4,512 | 2 |
  | Rent Received on Locker | 15,000 | | 2 |

  - **Allotment:** `Closed`, 23-10-2026, refund ₹1,39,512.
  - **`locker_closures`:** earned 4,512, rent 15,000, deposit 1,50,000.
  - **TD:** closed, with a trn row (calculated and paid 4,512, deposit paid 1,50,000).
  - **Rent:** a row receiving ₹15,000.
  - **Locker 104:** `Vacant`, back in the available list. The preview shows no allotments.
- **Second approval** of the same staging returned *no longer pending approval*.
- **Clean-up:** every row was deleted, the test user and fixtures included. `ecs_test` then matched the pre-test
  snapshot: voucher, staging, TD, `mem_trn` maxima, locker table counts and locker statuses.

Not run live: an adjustment-mode closure, a receipt (negative net), and an allotment without a deposit. The
calculator was hand-checked for these with a throwaway console project (12 cases, all pass).

# 42 — Modifications in Member Deposit Payment · FWD interest split

**Status:** implemented on 22-12-2026. The code change (§6) is made and tested on a copy of the `ECS` database, and the
seven posted vouchers (§7) are corrected. The screen has not been checked in a browser.

Applies to Member Deposit Payment (`account_transactions.acc_id = 27`), specified in
[39-member-cancellation.md](39-member-cancellation.md). The reference voucher is `voc_id = 14290010156`
(member 05053, 25-11-2026, branch 1429).

## 1. Problem

Interest on the Family Welfare Deposit (FWD) is 4%. Half belongs to the member's own FWD and half to the Family
Welfare Scheme (FWS). On ₹111 of interest, the voucher credited ₹56 to FWS but never passed the member's ₹55 through
the FWD ledger or the member's FWD account.

The member was paid the correct amount. The voucher balances at ₹17,208 and the net of ₹17,152 is right. What is
missing is the record of the member's share: a receipt into FWD and its payment out again, ₹55 each.

## 2. Where the split comes from

The rates and ledgers are in `deposit_masters`. For FWD in branch 1429 (`deposit_id = 1429000002`):

| Column | Value | Meaning |
| --- | --- | --- |
| `percentage_towards_deposit` | 2 | Member's share, credited to the same FWD |
| `percentage_towards_other_ledger` | 2 | Scheme's share, credited to FWS |
| `led_id` | 14290000028 | FWD SUBSCRIPTION (FWD) |
| `other_led_id` | 14290000029 | FWD SCHCEME (FWS) |
| `interest_led_id` | 14290000067 | INTEREST PAID ON FWD |

Read these from the table. Do not hard-code the percentages or ledger ids.

## 3. Rule

Let `I` be the total FWD interest being settled (unpaid recorded interest plus fresh interest).

1. **Scheme share** = `I × percentage_towards_other_ledger ÷ (percentage_towards_deposit + percentage_towards_other_ledger)`,
   rounded to the nearest rupee with half a rupee rounded up. This is the current calculation and does not change.
2. **Member share** = `I − scheme share`. Never round it separately, so the two shares always add up to `I`.
3. Post the member share as a receipt into FWD and a payment out of FWD, on the same voucher.
4. If the member share is zero, or the deposit has no scheme split, post nothing extra.

For ₹111: scheme share = 55.50, rounded to **₹56**. Member share = 111 − 56 = **₹55**.

## 4. Voucher entries (`fin_voucher_trn`)

| Ledger | Name | Receipt now | Payment now | Receipt required | Payment required |
| --- | --- | ---: | ---: | ---: | ---: |
| 14290000024 | Share capital | 0 | 100 | 0 | 100 |
| 14290000026 | Thrift deposit | 0 | 12,000 | 0 | 12,000 |
| 14290000066 | Interest on thrift deposit | 0 | 145 | 0 | 145 |
| 14290000028 | FWD, deposit balance | 0 | 4,852 | 0 | 4,852 |
| 14290000067 | Interest on FWD | 0 | 111 | 0 | 111 |
| **14290000028** | **FWD, member share of interest** | – | – | **55** | **55** |
| 14290000029 | FWS | 56 | 0 | 56 | 0 |
| 14290000103 | Sundry Cr General (see note) | 17,152 | 0 | 17,152 | 0 |
| | **Total** | **17,208** | **17,208** | **17,263** | **17,263** |

- Save the ₹55 receipt and the ₹55 payment as **two rows**, not one row with both amounts. The migrated cancellation
  vouchers use two rows (for example 14290010107 and 14290010108).
- Both rows use the same `status = 'DP'`, member, narration and deposit id as the other FWD rows.
- `fin_voucher.voc_amt` becomes 17,263.
- Note: the request calls ledger 14290000103 "Cheque". In `fin_ledger` it is SUNDRY CR GENERAL. Its amount does not
  change.

## 5. Member deposit entries (`deposit_trn`)

| Row | Status | `receipt_amount` | `paid_amount` | `interest_calculated_amount` | `interest_paid_amount` |
| --- | --- | ---: | ---: | ---: | ---: |
| 14290536407 (existing) | P | 0 | 4,852 | 0 | 0 |
| 14290536408 (existing) | I | 0 | 0 | 111 | 111 |
| **New row** | P | **55** | **55** | 0 | 0 |

- The new row has the same `voc_id`, `mem_id`, `deposit_id` and `trn_date` as the existing rows, and the next
  `trn_id` and `trn_slno`.
- Leave `interest_calculated_date` empty, so the row is not read as an interest calculation.
- The interest row stays at ₹111. It records the full interest on the deposit, including the scheme's share.
- The FWD balance stays at zero, because the new row receives and pays the same amount.

## 6. Code changes

| File | Change |
| --- | --- |
| `Dto/MemberDepositPaymentVM.cs` | Two new line kinds, `WelfareShareReceived` and `WelfareSharePaid`, **at the end of `MemberSettlementKind`**. Staged records store the kind as a number, so a new kind in the middle would change the meaning of saved cancellations. |
| `BusinessLogic/Concrete/MemberDepositPaymentHandler.cs` | `AddDepositsAsync` adds the two lines on `product.Led_Id`, just before the scheme share. |
| `BusinessLogic/Concrete/MemberDepositPaymentPosting.cs` | `PostAsync` creates one `deposit_trn` row for the pair (§5). The voucher rows and `voc_amt` follow from the settlement lines. |

The lines are labelled "FWD interest to deposit" and "FWD interest to member" on the screen and in the voucher rows. The
screen component lists every settlement line, so it needed no change. There are no table or column changes.

**Effect on the screen.** Total payable and total recoverable each rise by the member share, so they match the voucher.
For the reference case they become ₹17,263 and ₹111. The net payable stays at ₹17,152.

**Pending cancellations.** Any cancellation staged before the change is deployed will be refused at approval, because
its figures no longer match. Approve or reject pending ones first, or have the Maker initiate them again. The `ECS`
database had none pending when this was drafted.

**Spec 39.** Its rules and review examples are updated for the new totals.

## 7. Vouchers already posted

Seven cancellations in the `ECS` database, all dated 25-11-2026, had the same omission. The 640 migrated FWD
cancellation vouchers that carry interest and a scheme share all have the FWD receipt, so they need no correction.

| `voc_id` | FWD interest | FWS (posted) | Member share added | `voc_amt` before | `voc_amt` corrected |
| --- | ---: | ---: | ---: | ---: | ---: |
| 14290010150 | 943 | 472 | 471 | 1,62,092 | 1,62,563 |
| 14290010151 | 579 | 290 | 289 | 84,548 | 84,837 |
| 14290010152 | 1,822 | 911 | 911 | 3,06,222 | 3,07,133 |
| 14290010153 | 251 | 126 | 125 | 73,351 | 73,476 |
| 14290010154 | 166 | 83 | 83 | 24,398 | 24,481 |
| 14290010155 | 111 | 56 | 55 | 17,911 | 17,966 |
| 14290010156 | 111 | 56 | 55 | 17,208 | 17,263 |

**Decision:** correct all seven. **Done on the `ECS` database on 22-12-2026** with
[42-modifications-in-member-deposit-payment.sql](42-modifications-in-member-deposit-payment.sql). All seven balance at
the corrected totals and each member's FWD balance is zero.

Any cancellation posted before the code change is deployed will need the same correction. The script covers
only the seven vouchers above.

- For each voucher it adds two `fin_voucher_trn` rows and one `deposit_trn` row, and updates `voc_amt`.
- All seven are corrected in one transaction. If any voucher is missing or its figures differ from the table above, the
  script stops and saves nothing.
- A second run skips vouchers already corrected.
- No ledger or member balance changes. The Day Book and the receipt and payment totals for 25-11-2026 do change, so
  reprint any that were already issued.
- 25-11-2026 was still the open business day when the script was run.
- The settlement breakdown saved with each cancellation is not changed, so Checker Dashboard still shows the original
  totals for these seven. The posted voucher shows the corrected ones.

## 8. Acceptance checks

1. Repeat the reference case. The voucher matches §4 and totals ₹17,263 on both sides, and `deposit_trn` matches §5.
2. With even interest (₹166), FWS and the member share are ₹83 each.
3. With ₹1 of interest, FWS gets ₹1 and no member share rows are created.
4. Cash, bank and adjustment settlements all balance, and the net paid to the member is the same as before the change.
5. A member with no FWD interest gets the same voucher as before.
6. The Members Cancellation report shows FWD payment ₹4,907 (4,852 + 55), FWD recovery ₹55 and net ₹17,152.
7. The member's FWD balance is zero after approval, and the personal register shows the ₹55 in and out.
8. The seven existing cancellations still open correctly from Checker Dashboard.

## 9. To confirm

**Is one `deposit_trn` row right?** The code and the script follow the request: one row with receipt 55 and payment 55.
The migrated vouchers use two rows, one for each side. Balances are the same either way.

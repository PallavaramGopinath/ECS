# 39 — ECS member cancellation · Member Deposit Payment

**Implementation specification.** In Member Transaction (`/member-transactions`), select **Member Deposit Payment** (`account_transactions.acc_id = 27`). The ECS component is `Infin8.Coapp.UI.Client/Components/Member/Member_Deposit_Payment.razor`. It uses the existing Member Transaction entry point and Checker workflow.

## 1. Settlement and cancellation

Settle what the society owes the member against what it must recover from the member. Calculate both sides as at the branch business day. Display any net amount payable and settle it by direct payout or by the adjustment entries in §4. Collect any shortfall before cancelling. On successful final save, close the settled accounts and set `mem_master.memberstatus = 2` in the same commit, including when the net settlement is zero. Keep the member number, identity and transaction history available for the subsequent dividend calculation and payment.

### What to show on the component

| Side | Separate rows |
| --- | --- |
| Payable to member | Refundable share capital, member suspense creditors, refundable thrift and family welfare deposits and other eligible member deposits, savings balances where applicable, related interest, and declared unpaid dividend by year. Show eligible fixed deposits, recurring deposits and security deposits separately, subject to §6. |
| Recoverable by society | Outstanding principal by loan account, ordinary interest, applicable penal interest, member suspense debtors, and any other confirmed recoverable balance. Show a blocker against any account or obligation that prevents cancellation. |

Show the member number and name, business date, account or ledger and identifier, principal or balance, unpaid interest already recorded, fresh interest and charges where applicable, and the amount to settle. Show total payable, total recoverable and **net settlement = total payable − total recoverable**. Derive the amounts on the server. A cancellation settles the applicable balances in full.

| Net result | Settlement treatment |
| --- | --- |
| Positive | Use a direct cash or bank payout, or add balancing accounts under Adjustment. Record any required bank reference. |
| Zero with balances to offset | Post the offset and complete cancellation. There is no cash or bank movement. |
| Zero with all balances already clear | Allow status-only cancellation. Record the business date and approval. |
| Negative | Display the amount still due from the member. Collect and post the shortfall through the existing receipt flow first. Refresh the settlement from posted balances and continue only once the recalculated net is zero or positive. |

## 2. Balances and interest as at the business day

- Use the branch’s open business date and financial year. Before Day Begin, preview and prepare an adjustment using the next unprocessed branch date and its covering financial year. Direct payout initiation and all approvals require an open day. Use posted, valid, non-deleted records for that branch, member and account as at that date. If the date changes before approval, refresh the settlement and obtain approval for the new figures.
- **Payable interest.** For each interest-bearing deposit or savings account in scope, show unpaid interest already recognised and calculate any additional interest due as at settlement. Use the product's balance history, rates, last covered date and closure rules. Account for previous payments and postings once, including accrued or provided interest where applicable. Follow the product's maturity or premature-closure treatment where relevant.
- **Thrift and family welfare deposits.** Group balance movements on the same date. Calculate fresh interest up to each balance movement date, rate effective date and the settlement date. Round each period to the nearest rupee, with half rupees rounded up, then add the rounded amounts. For family welfare only, apply the configured member and scheme split once to the combined unpaid and fresh interest. Post the member's share as a receipt into the deposit and a payment out of it ([spec 42](42-modifications-in-member-deposit-payment.md)).
- **Recoverable interest.** Calculate the full loan payoff as at the same business day, including unpaid ordinary interest and fresh accrual. Calculate penal interest separately wherever the scheme applies it. Reuse the existing ECS loan and product calculations, including their date boundaries, balance or rate changes and rounding. A demand figure alone can omit accrual or payments since the demand date.
- Use the branch's scheme and ledger mappings. Surface missing rates, missing mappings, pending transactions and encumbrances against the affected accounts so the operator can resolve them. An account with an unresolved balance cannot be marked settled. Apply the existing product rules for linked loans and deposits, lien release and account closure.

## 3. Dividend at cancellation and after General Body approval

1. **Pay dividend already due.** Include posted and approved unpaid dividend available as at the business date. Group by dividend period and `PbleMaster_Id` (`mem_payable_master.pbletype = 1`). Use the positive balance of dividend calculated less dividend already paid from the member's posted entries. Record the payment against each original payable period in `mem_trn` through the mapped dividend payable ledger. This clears the amount from the pending list once paid.
2. **Defer dividend awaiting approval.** A dividend that the General Body has yet to approve, including the current financial year's dividend in the usual case, contributes zero to the cancellation payout. A prior-year dividend awaiting approval follows the same rule. The component does not estimate, accrue or pay undeclared dividend.
3. **Include eligible inactive members in the later dividend run.** Retain the business date of cancellation and the member's share capital history. When the General Body approves a period, use the approved dividend rules and historical qualifying share balances for that period. Include the eligible portion before cancellation even if the member is now inactive and the share balance is zero. Apply the approved period cutoff to determine entitlement.
4. **Pay later through Member Dividend Payment (`acc_id = 29`).** The authorised operator must be able to find the inactive member, view the newly posted payable by year, and pay it under the same member number while the member remains inactive. Verify eligibility in both the calculation and payment paths. The receipt of a later dividend leaves ordinary ECS demand stopped.
5. **Other transactions after cancellation.** A cancelled member (`memberstatus = 2`) can still transact on suspense, share capital, dividend, FD, RD and other accounts through Member Transaction, under the usual rules of each account. For example, a net payable left in SUNDRY CR GENERAL is paid by Member Suspense Creditor against a bank ledger. Only a second cancellation is refused.

## 4. Save and posting

1. **Maker.** Select the member and review the settlement breakdown and mode. Stage the account and amount breakdown for the Checker when the net is zero or positive. If there is a shortfall, refresh the settlement after the receipt has posted. The member remains active while the request is pending.
2. **Checker.** Recalculate all balances and interest using current posted data and validate membership status, settlement mode and account eligibility. If the recalculated net is negative, return the request for collection of the shortfall. If any other material amount, business date or account eligibility changed, return the request for a fresh review. Prevent duplicate pending cancellations and ensure a retry or concurrent approval can produce only one settlement.
3. **Post atomically.** Post the gross payment and recovery splits to their mapped ledgers and matching member or product subledgers. For a direct payout, pay any positive net directly to the member. For an adjustment, post the additional accounts on the same voucher. Allocate posting IDs in the branch’s ECS namespace. Link the amounts, account closures, approved cancellation date and member status change to the same saved settlement. Update `mem_master.memberstatus = 2` only on successful final save, including zero-balance cancellations. Rejection or a posting failure leaves the member active and rolls back any entries from the cancellation attempt. Use the existing inactive-member rules to stop ordinary demand and prevent a pending recovery for a settled account from posting again.
4. **Voucher and reporting.** Preserve the member reference and the `DP` marker used by the Members Cancellation report. For a cash payout, the cash control row records the physical payment in the cash book and represents a cash credit in the ledger balance check. After a posting commits, show the applicable receipt and payment vouchers, with their posted numbers, business date, ledger splits, bank references and totals. Support printing a member copy and an office copy. In Checker Dashboard, select the business date under **Approved member cancellations** to reopen the voucher after Day End. A status-only cancellation with no accounting entries has no voucher.

### Adjustment with other accounts

Select **Adjustment → Payment → Member Deposit Payment** and choose **Initiate cancellation**. The default adjustment mode adds the gross recoverable amount under Receipt and the gross payable amount under Payment. No cash or bank credit is generated automatically. Direct bank payout remains available as a separate mode after Day Begin.

Add balancing entries through **Transaction Type** and **Select Account**. Show the same active member and shared accounts from `account_transactions` as an ordinary Member Transaction for the chosen side. Selecting Member Deposit Payment again opens the existing cancellation. Use **Receipt → Ledger Entry → SUNDRY CR GENERAL** to leave the net amount payable in that creditor ledger. Where the branch maps a member suspense ledger, post the member subledger as well. Product accounts open their usual forms and use their normal posting rules on the same voucher. A balance already paid by cancellation cannot be refunded a second time. Use one entry per account and ledger. Delete an entry to replace it. Removing the cancellation discards the whole draft.

**Make Transaction** requires equal totals to the paise. The server checks the totals on submission and again on approval. The Checker approves or rejects all entries together. Approval requires the same business date, financial year and settlement figures. All approved entries share the same voucher ID, including any bank references.

## 5. Review examples

| Case | Expected result |
| --- | --- |
| Thrift at 8% from 1 April to 1 June 2026. Start at ₹10,000 and add ₹400 and ₹600 on 1 May. | Round April’s ₹65.7534 to ₹66 and May’s ₹74.7397 to ₹75. Fresh interest totals ₹141 at preview, initiation and approval. |
| Family welfare at 4% from 1 April to 25 November 2026. Start at ₹69,119 and add ₹200 on the first of each month from May through October and on 5 November. | The eight periods give ₹227 + ₹235 + ₹229 + ₹237 + ₹238 + ₹231 + ₹270 + ₹155 = ₹1,822. With no booked interest and an equal split, allocate ₹911 each to the member and scheme. |
| Payable ₹25,500, including ₹500 declared unpaid dividend and ₹1,000 deposit interest, against ₹9,200 recoverable including ₹200 loan interest | Show and pay ₹16,300. Clear both sides, record the dividend payment against its year and set `memberstatus = 2` in the committed posting. |
| A dividend period shows ₹1,200 declared and ₹400 already paid. The current year is awaiting General Body approval. | Include ₹800 for the declared period. After later approval, calculate the eligible current-year dividend from the historical share balance and allow its payment to the same inactive member. |
| One loan receipt or dividend payment posts after the Maker stages cancellation | The Checker sees a changed breakdown and the Maker reviews the refreshed figures before posting. |
| Payable ₹4,000 and recoverable ₹4,500 | Show a ₹500 shortfall and keep the member active. After the ₹500 receipt posts, recalculate and allow cancellation once the net is zero or positive. |
| Payable and recoverable offset exactly | Post the underlying entries and complete cancellation with no external payout. |
| All balances are already clear | Approve the cancellation and set `memberstatus = 2` without issuing a voucher. |
| Approval fails or two operators attempt to approve the same cancellation | Failed posting leaves the member and books unaltered. Simultaneous approvals yield one committed settlement. |
| Today is open and tomorrow is unprocessed | Preview and post on today’s business date. After Day End, allow adjustment preparation for the next working day. Block approval until that day opens. |
| Adjustment with ₹1,62,563 payable and ₹943 recoverable, both including the member's ₹471 share of family welfare interest | Initiate before Day Begin. Verify that a receipt of ₹1,61,619.75 leaves ₹0.25 outstanding. Add ₹0.25 on another ledger, submit, open the business day and approve. Verify that the receipt and payment vouchers each total ₹1,62,563. |
| Checker approves a member settlement with a sundry creditor adjustment | Verify that every `fin_voucher_trn.voc_narr` and Day Book Particulars entry uses the branch member record at approval, e.g. `Mem No 00042, Per.No 00127, SAMPLE MEMBER`. Preserve leading zeros, omit a missing Per.No and retain applicable loan, account or dividend period references. Check both voucher copies and reprint. |
| Select Receipt → ECS Loan Recovery while Member Deposit Payment is pending | Show a read-only popup with the staged loan principal, interest and penal interest by loan. Include fresh amounts once. If the only recoverable lines are the ₹471 and ₹472 shares of family welfare interest, show that no loan balance is due. Closing the popup leaves the draft and totals unchanged. Block separate recovery at staging and approval, including from another session in the branch. |
| Additional payment and sundry creditor receipt | Check that Payment and Receipt show the same options before and after initiating. Starting at ₹1,62,563 payable and ₹943 recoverable, add a ₹10.01 payment and a ₹1,61,630 sundry creditor receipt. Reject submission until the remaining ₹0.01 receipt is added. Both voucher totals must be ₹1,62,573.01. |
| Approved cancellation has moved to Day End history | Reopen the same voucher and settlement record. Keep the historical dividend cutoff and refuse a second cancellation. Other transactions of the member stay allowed (see §3, item 5). |
| Two branches post a settlement and a recovery | Each allocates voucher and subledger IDs in its own branch namespace, skipping any already occupied IDs. |
| A pending dividend was calculated with the wrong rate | Discard the pending run and recalculate the same period. A transferred run cannot be discarded. |
| An early FD closure recovers ₹100 of excess interest already paid | Credit ₹100 to the branch’s mapped FD excess-interest ledger. |

## 6. Confirmed product and membership rules

- Include eligible singly held fixed, recurring and security deposits. Require separate handling for joint accounts and accounts pledged under a lien. Use the product's existing interest and closure rules. Credit any excess FD interest recovered at early closure to the mapped FD excess-interest ledger.
- Use the configured branch deposit and welfare percentages and ledger mapping for the family welfare allocation. Missing or inconsistent configuration blocks settlement.
- The membership update sets `mem_master.memberstatus = 2`. The approved staging record and its Day End history retain the business date for the later dividend calculation, including a cancellation with no accounting entries.
- The existing Dividend Calculation screen calculates the General Body's approved rate for the selected period and transfers the payable to member accounts. Calculate from historical share capital movements up to the applicable cutoff. An administrator can discard an untransferred calculation and recalculate the same period. Transfer creates payable subledger entries using the existing dividend workflow. Payment is made through Member Dividend Payment.

[Account catalogue setup](39-member-cancellation.sql) updates transaction 27 in environments where the entry needs enabling. The feature uses the existing schema.

## References

- TSIS `TSISWF/TSIS/uc_DepositPayment.cs`, especially `BtnGetPaymentDetails_Click` and `UpdateDepositPaymentObject`. The WinForms component reads share capital, suspense payables, savings, member deposits and year-wise unpaid dividend and deposit interest. It hands off payment entries under `DP` and requests status 2 when a payment is entered. Its date and family welfare options provide context for ECS review.
- ECS `Pages/Member_Transaction.razor` initiates transaction 27 and `StagingController` routes approval to the ECS settlement workflow. Existing dividend payment uses case 29. `ReportsMemberRepository.GetMemberCancellationVouchersAsync` recognises posted `DP` vouchers.
- [ECS demand and inactive members](12a-ecs-demand-calculation.md), [RD refund and product closure](16-rd-refund.md), [deposit interest design](36-deposit-interest-calculation.md), and [ECS account and ledger references](37-onboarding.md).

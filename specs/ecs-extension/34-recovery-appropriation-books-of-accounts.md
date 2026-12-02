# Save Recovery Appropriation — posting to the books of accounts

**Draft for review · 2 December 2026 · ECS Recovery Appropriation**

When the Checker selects **Save recovery** for a pay office, post one balanced adjustment voucher for that branch, demand and office. Credit the ledgers for the amounts actually recovered. Debit the remittance ledger or ledgers selected from the drop-down. Store the receipt number and payment number separately on the same voucher.

## Receipt ledger mappings

Use the approved collection for each head, including its arrear and current portions. Resolve each account and ledger within the posting branch. Add together amounts that resolve to the same receipt ledger only after identifying each component. Omit zero amounts.

| Recovery | Account and ledger lookup | Amount credited |
| --- | --- | --- |
| Loan principal | Match `loan_master.scheme_id` to `loan_schemes.scheme_id`. Use `prlled_id`. | Principal collected, including any principal collected in advance |
| Loan interest | Same loan scheme, `intled_id` | Ordinary interest collected |
| Loan penal interest | Same loan scheme, `piled_id` | Penal interest collected |
| Deposit | Match `deposit_trn.deposit_id` to `deposit_masters.deposit_id`. Use `led_id`. | Deposit contribution collected |
| Interest on deposit | Same deposit master, `interest_led_id` | Ordinary interest explicitly recovered on the deposit |
| Penal interest on deposit | Same deposit master, `pi_led_id` | Deposit penal interest collected |
| Recurring deposit (RD) | Match the receipt’s `td_id` to `termdeposit_master.td_id`, then its `tdscheme_id` to `termdeposit_schemes.tdscheme_id`. Use scheme `led_id`. | RD instalment amount (`rd_receipt`) |
| Interest on RD | Same RD scheme, interest ledger requested as `interest_led_id`. The ECS model maps `IntLed_Id` to `intled_id`. | Ordinary interest explicitly recovered on the RD |
| Penal interest on RD | Same RD scheme, penal ledger requested as `pi_led_id`. The ECS model maps `PiLed_Id` to `piled_id`. | RD penal amount (`rd_pi_receipt`) |
| Suspense debtor | Match the appropriated debtor ledger to `map_suspenseaccounts.led_id` with `sus_type = 1`. Use that same `led_id` in `mem_trn` and the voucher detail. | Debtor recovery (`debtor_total_collection`), with `mem_trn.trn_type = 1` |
| Suspense creditor | Match the appropriated creditor ledger to `map_suspenseaccounts.led_id` with `sus_type = 2`. Use that same `led_id` in `mem_trn` and the voucher detail. | Creditor receipt, including excess recovery (`creditor_collection`), with `mem_trn.trn_type = 2` |

**Ordinary interest on deposits and RDs needs an amount source.** The current appropriation records the contribution or instalment and the penal collection. Its transaction models also record interest calculated and interest paid to the depositor. Neither field measures interest recovered. To support the two ordinary-interest receipt lines above, identify or introduce a distinct recovered-interest amount for each product, carry it from Maker appropriation through Checker review, include it once in the total and retain it on the member’s receipt. The source and allocation priority for these two amounts need business confirmation. A configured interest ledger alone creates no posting.

## Voucher header and detail

| ECS record | Required values on a positive save |
| --- | --- |
| `fin_voucher` | One header with `voc_id`, branch business day in `voc_date`, adjustment type `voc_type = 2`, `voc_amt` equal to the office recovery, office and demand period in the narration, branch, financial year, saving user and verified status. |
| Receipt number on the header | Populate `voc_rpt_slno`, `voc_rpt_mode = AR` and `voc_rpt_no = AR/<receipt serial>` using the branch and financial year’s receipt sequence. |
| Payment number on the header | Populate `voc_pmt_slno`, `voc_pmt_mode = VR` and `voc_pmt_no = VR/<payment serial>` using the corresponding payment sequence. Preserve the ECS combined `voc_no` format, e.g. `VR/18-AR/42`. |
| `fin_voucher_trn` receipts | For each resulting receipt ledger, write the header’s `voc_id`, `led_id`, the credit in `voc_rpt`, and zero in `voc_pmt`. |
| `fin_voucher_trn` payments | For each selected remittance row, write the same `voc_id`, the selected `led_id`, zero in `voc_rpt`, and the debit in `voc_pmt`. Preserve the split if the office remits to multiple ledgers. For a bank ledger, retain the cheque or reference details in the linked `fin_voucher_bank` row. |

The sum of `voc_rpt` and the sum of `voc_pmt` must **each** equal `fin_voucher.voc_amt` and the approved office collection to the paise. The voucher amount counts the recovery once.

## Save controls

- Maker appropriation stages the split. Checker save rechecks it against current records. Apply the existing different-user rule and Admin exception. An office already saved, an ambiguous office status or a stale appropriation blocks posting.
- Validate each positive head’s ledger and suspense type, each selected payment ledger and amount, and the balance before committing. On failure, identify the affected account or ledger and leave the office available for correction.
- Commit the header, all voucher lines, bank details, member or product receipts and the office’s saved status together. Link the office and receipts by `voc_id`. Use the branch business day for the voucher and the established receipt dates for the subledgers. A repeat or concurrent save must produce at most one active voucher for the office and demand.
- A nil recovery with zero remittance records the office as saved without issuing voucher numbers. For a permitted deletion, reverse the records by the saved voucher ID. A Recovery Refund must reduce the ledger originally credited for each component, including older RD vouchers where instalment and penal amounts share a ledger.

## Worked acceptance check

Assume an office remits **₹1,500.00** to the bank ledger selected in the drop-down. For this example, ordinary interest on both deposit products is zero and the receipt ledgers are distinct.

| Voucher detail | Receipt / credit | Payment / debit |
| --- | ---: | ---: |
| Loan principal / interest / penal (three lines) | ₹900 + ₹100 + ₹20 | |
| Deposit contribution / penal (two lines) | ₹200 + ₹10 | |
| RD instalment / penal (two lines) | ₹150 + ₹5 | |
| Suspense debtor / creditor excess (two lines) | ₹80 + ₹35 | |
| Selected bank ledger | | ₹1,500 |
| **Totals** | **₹1,500** | **₹1,500** |

Verify that the RD product ledger receives ₹150 and its penal ledger receives ₹5. Trace both amounts to the member’s RD receipt and the same voucher. Retrieve **both** numbers from the header using the office’s saved voucher ID.

Once recovered-interest sources are defined, repeat with ₹12 ordinary deposit interest and ₹8 ordinary RD interest. The two interest ledgers must receive ₹12 and ₹8 respectively, and the office collection, selected payments and header amount must each be ₹1,520. A ₹1,519.99 payment total, a missing ledger for a positive head, or a mismatched suspense type must reject the entire save. A retry after a successful save must leave one voucher.

## Reference findings

- **TSIS WinForms.** `TSISWF/TSIS/frmTSISRecoveryAppropriation.cs`, method `SaveRecovery`, passes receipt and payment numbers and the selected payment rows to the service. `TSISWF/TsisDataAccess/DatabaseDemand.cs`, method `SaveRecovery`, writes one header, payment rows, grouped recovery receipts and member transactions within one database transaction. Its RD voucher query groups the RD receipt under the scheme deposit ledger. The three-head RD mapping above follows the requested ECS behavior.
- **Current ECS.** `Infin8.Coapp.BusinessLogic/Concrete/EcsRecoveryHandler.cs`, method `SaveAsync`, already writes the header, both numbers and balanced detail. It splits loan collections into three heads and deposit collections into contribution and penal. It currently credits the full `rd_total_receipt` to one RD ledger even though the member receipt records instalments and penal separately. The suspense path uses the demand’s ledger ID and checks that the ledger belongs to the branch. The requested type check also binds that ledger to its suspense classification.
- **ECS field and workflow references.** See `Infin8.Coapp.Repository/Concrete/EcsRecoveryRepository.cs` for ledger lookups, the `Mem_Demand`, `Deposit_Trn`, `TermDeposit_Trn` and `TermDeposit_Schemes` models for collection and ledger fields, and ECS specs 13, 13a and 33 for save, refund, approval, dates and office status rules. Findings are from source review. The amounts and voucher numbers above are illustrative.

## Implementation and verification · 2 December 2026

Checker save now posts the RD instalment and penal recovery to their scheme ledgers and checks each positive suspense collection against the branch’s debtor or creditor mapping. The saved-office detail reads both voucher numbers from the header. Recovery writes take a transaction-scoped lock per branch before reading the office state and allocating IDs.

Apply [the additive SQL](34-recovery-appropriation.sql) on each ECS database before deploying this version. It creates `ecs_recovery_receipt_ledgers`, which records each new loan, deposit and RD receipt’s ledger assignments in the posting transaction. Refund uses these assignments even if the scheme is subsequently remapped. For pre-existing vouchers, refund reconstructs the original combined RD treatment and checks the distribution of all active receipts against the saved credits. A discrepancy requires review. Ordinary recovered interest on deposits and RDs remains pending confirmation of its amount source and allocation priority.

The worked ₹1,500 case passed through Maker appropriation and Checker save with synthetic records in a disposable PostgreSQL schema. The nine expected credits matched, including ₹150 and ₹5 for RD. Two remittance rows of ₹1,300 and ₹200 balanced the voucher and retained the bank reference. The saved-office Blazor component rendered both header numbers. Additional checks covered:

- Self-approval, a stale appropriation, a one-paise shortage, fractional paise, a missing RD penal ledger and incorrect debtor and creditor classifications.
- Simultaneous Checker saves, a repeated save, a nil office, and an RD scheme where instalment and penal shared one ledger.
- Refund after a scheme change, refund of a legacy combined RD credit, rejection of a legacy ledger mismatch, and reversal by the office’s saved voucher ID.

---
name: posted-book-vouchers
description: Apply the PCARDB and ECS printable voucher requirement when developing a transaction that posts to the books of accounts, including recovery appropriation, member transactions and accounting transactions.
---

# Print vouchers after posting

Trace the page's save through the live host to the point where the books are committed. In a Maker/Checker flow, display the vouchers to the operator whose approval posts the transaction. A staged, failed, reversed or nil posting with no active voucher has nothing to issue.

Use the committed voucher ID and the authenticated branch to read the posted header, active ledger lines and relevant bank references. Determine which sides were issued from the posting's accounting rules. An adjustment can have distinct receipt and payment numbers on one header. Preserve each number, the branch business date, narration, actual ledger splits and paise totals. Identify the member or pay office to whom the posting belongs.

Display the applicable receipt and payment vouchers automatically after success. Provide one print action that produces a customer/member copy and an office audit copy of each voucher, clearly labelled and separable for filing. Keep printing and reprinting read-only, including after a cancelled print or a preview error. Allow an authorised operator to reopen the same vouchers from the saved record.

For ECS recovery, see spec 34 and the recovery voucher action in EcsRecoveryController. The employer remittance is posted once per pay office. For another workflow, inspect its existing receipt/payment reports and reuse them when they include all posted lines. Develop the transaction flow requested in the current task.

Verify the path from commit to preview, the printed copies against the saved numbers and totals, and reprint without a second posting. Include one-sided postings, adjustments, nil saves and rejected approvals where the workflow supports them.

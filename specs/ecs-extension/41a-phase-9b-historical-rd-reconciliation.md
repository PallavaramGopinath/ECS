# 41a · Phase 9b — Historical RD cancellations, replacements and allocation evidence

**Technical proposal for review · 21 December 2026 · ECS · Branch 1429 · Cutover blocked**

Companion to [Phase 9a §§3, 6–8](41a-phase-9a-reconciliation-refinement.md), [41a technical specification](41a-day-end-interest-and-demand-technical.md), [RD refund §5.4](16-rd-refund.md) and the [read-only cutover rehearsal](41a-cutover-checks.md).

The owner approved the 1429 investigation plan and clearance principles on 21 December 2026. The evidence model, decision rules and implementation sequence below are proposed technical refinements. No individual cancellation, entitlement, allocation, settlement or opening is approved by this document. No implementation, SQL, data change, demand regeneration, posting, branch registration or activation is authorised.

## 1. Purpose and boundaries

Determine whether a closed recurring deposit (RD) was settled exactly once despite deleted historical transactions. Explain every cancelled row, establish which transaction took financial effect and bind each interest payment to the correct voucher allocation. Only an independently accepted case with zero reconciled opening can qualify as historically settled.

- Limit the first evaluation to a deliberately selected, disabled ECS branch 1429 in `ecs_test`. Validate branch identity independently of the evidence file. Keep the existing path for 11005, PCARDB, other branches and other products. Never infer eligibility from an account number, voucher number or baseline count.
- “Demand regeneration” means identifying a previously superseded instalment demand. The checker must never regenerate a demand, revive a deleted row, simulate a financial reversal by changing the ledger, or change a payment date.
- Keep live RD refund, recovery, Day End, current posting validation, deposit penalty and precision rules unchanged. Open or discontinued RD 14290000615 remains an R9 investigation. The four early closures below require their own entitlement evidence.
- Branch-level evidence remains incomplete even if every closed RD passes. Existing opening, calendar, future-effective recovery, shadow, operational and activation gates remain in force.

## 2. Regression baseline and evidence provenance

Use the 21 December 2026 review of `ecs_test` and the restricted evidence-request register (1429 Decisions, 1429 RD history, RD holds), clearance workbook (Settlements, Shared groups, Groups, Sources) and branch evidence archive (1429.json, Voucher-legs.csv). The diagnostic boundary was 13 November 2026 after the last completed day of 12 November. It is not an approved cutover date. Recompute on each new snapshot. Keep original full IDs, member records, evidence files and detailed exports outside version control. Numeric suffixes in the examples identify review cases only.

### 2.1 Account-level reconciliation

| Exclusive review category | RDs | Interest INR | Required next step |
|---|---:|---:|---|
| Supported, no held accounts in the group | 105 | 253,952 | Confirm entitlement and allocation individually |
| Supported in mixed groups | 44 | 125,177 | Reserve the remainder under §6 |
| History only | 107 | 275,655 | Resolve every historical exception |
| Allocation only | 27 | 80,145 | Establish individual debit identity |
| Both history and allocation | 44 | 65,655 | Pass both checks independently |
| Early payment | 4 | 8,645 | Reconstruct entitlement under §5 |
| **Total across 89 RD voucher groups** | **331** | **809,229** | **149 referred for 379,129 and 182 held for 430,100** |

The 44 supported RDs in mixed groups and the 44 held for both reasons are different populations. The original 9a mechanical screen proposed 153. The maturity check moves four of those to hold. Preserve both classifications in the comparison report. The 151 accounts with history issues are also distinct from the clearance package's 151 settlement candidates across RD, FD and loan products.

### 2.2 History and allocation counts overlap

- 151 RDs have history flags (107 + 44). All have deleted transactions. Of those, 46 have only deleted demand rows and 105 have at least one deleted financial movement.
- 300 deleted **rows** comprise 187 demand-only rows, 96 receipts and 17 settlement rows. The initial comparison found active same-day demand amounts for all 187 and matching same-day financial amounts for 91 receipts and 12 settlements. The remaining five receipts and five settlements are detailed in §8. These comparisons establish candidate links only. They do not prove unique replacements or actual cash movement.
- 71 RDs have allocation flags (27 + 44). Resolving a history flag leaves the allocation flag intact. Report distinct sources, accounts, deleted rows and groups separately. Deduplicate by full keys before deriving totals.
- If the snapshot changes, report additions, missing IDs, changed amounts, changed reasons and dependent reviews. Never force the expected populations or treat an empty extract as a successful reconciliation.

## 3. Current behaviour and implementation targets

| Current location | Gap | Required refinement |
|---|---|---|
| [EcsLegacyReconciliationRepository.cs](../../Infin8.Coapp.Repository/Concrete/EcsLegacyReconciliationRepository.cs) · `LegacySourcesAsync` | Active verified rows determine balances, but `bool_and(ok ...)` and `max(d)` cover all rows. A deleted demand can fail the same `Clean` test as a real reversal. The active payment query cannot explain the discarded history. | Keep raw 9a results. Add branch-scoped history detail and independently report validity, transaction signs, effective last movement, later activity, closure and principal. Never replace the check with an active-only filter. |
| Same repository · `LegacyLegsAsync` | Lookup starts with settlement vouchers. Earlier cancellations, candidate replacements and their other contributors may be outside this set. | Expand to the complete related voucher families and demand evidence. Retrieve raw status and deletion flags separately from active eligibility. |
| [EcsLegacyReconciliation.cs](../../Infin8.Coapp.BusinessLogic/Concrete/EcsLegacyReconciliation.cs) · `Read`, `Match`, `State` | One history reason hides independent failures. A supplied leg ID can select an equal amount. A structural amount check cannot establish premature entitlement. | Add RD-only evidence validation, independent reason sets, contract check, allocation reservations and a versioned review fingerprint. Validate the whole group before applying any decision. |
| [EcsCutoverHandler.cs](../../Infin8.Coapp.BusinessLogic/Concrete/EcsCutoverHandler.cs) | Accepted settlements can remove outside-inventory exceptions against the independent ledger control. | Consume only a unique, current, accepted RD result satisfying §7. Block duplicates before building account dictionaries. Keep all unrelated controls. |
| [41a-cutover-checks.cs](41a-cutover-checks.cs) | Existing fixtures and snapshot checks cover the 9a baseline. | Add deterministic 9b fixtures, baseline comparison and evidence-only rehearsal outputs. Preserve no-evidence and disabled-branch guards. |

## 4. Read model and replacement algorithm

### 4.1 Snapshot and identities

Read all inputs in one clean, read-only repeatable-read or serializable transaction. Verify the database, branch and disabled state first. Use the branch business date and financial year. A diagnostic date permits investigation only. Use the existing exclusive boundary for financial totals. Inspect subsequent rows for invalidation without including them in the earlier totals.

1. Start with the union of RD settlement candidates, previously reviewed RD identities and linked voucher contributors. A reopened master, missing settlement, fully deleted chain or account no longer returned by the active query must surface as a discrepancy. Keep missing masters and mappings visible through outer joins.
2. Load the RD master and scheme with member, contract, instalment value and period, rates, maturity, renewal, ledger, status and closure details. Retrieve **all** `termdeposit_trn` rows for each account, including deleted, pending, negative, zero, reversal and later rows. Retain `tdtrn_id`, `td_id`, `brcode`, `yr_id`, transaction and applied dates, `demand_id`, calculation references, instalment fields, principal, interest, penalties, status, deletion flags and voucher references.
3. Load linked demand masters, details, office status, appropriation and recovery links where available. Include `fin_voucher` headers and every `fin_voucher_trn` leg for cancelled, intermediate and surviving vouchers, including other members, products and principals in the batch. Capture authoritative cancellation, approval and payment references when available. If a link is absent in the schema, report missing evidence. Do not infer it from consecutive IDs.
4. Key a transaction by branch, product, account and transaction ID. Key a voucher leg by branch, year, voucher and leg ID. Retain actual dates independently from the contractual instalment period. Zero, null and branch-floor placeholders cannot establish a financial link. A demand-only row can have no financial voucher.
5. Preserve round-trip original monetary text. Compare financial amounts in exact decimal arithmetic, by component and direction. No aggregate rounding, tolerance, absolute-value conversion, offsetting negative amounts or reuse of the demand precision safeguard. Unsupported precision blocks the relevant case.

### 4.2 Classify each row before evaluating the account

| Row type | Test and treatment |
|---|---|
| Verified surviving movement | Active verified transaction with valid branch, account, contract, date, year and posting links. Include once in the independent balance. |
| Deleted demand candidate | Positive demand for an identifiable period with zero financial effect. Confirm no receipt, principal payout, interest calculation/payment, penalty assessment/receipt, other balance effect or independent posting. Check applied dates and coverage even on zero-money rows. Follow §4.3. |
| Deleted receipt or payout | Any financial component, including mixed demand and money. Follow §4.4. A deleted flag alone proves neither cancellation nor repayment. |
| Negative, reversal, contradictory or unclassified | Retain signed values and evidence. Block automatic resolution. Trace the full sequence and any compensating entries. An active unexplained negative or inconsistent status remains a blocker. |
| Later activity | Display separately. Check for reopening, renewal, transfer, reversal, repeated payment, changed entitlement or coverage. Do not discard a later row merely because its amount is zero. |

Emit the original `Clean` flag alongside each failed predicate. Resolve only the specific predicate supported by reviewed evidence. Require a valid closed master and scheme, confirmed final effective payout, no unexplained later activity, verified zero principal and all original non-history safeguards. A deleted abnormal attempt can only be explained through enhanced review of its cancellation and lack of surviving effect. Never normalise its signed amount.

### 4.3 Prove a superseded demand

Match within the same branch, RD, member, scheme, business period, intended instalment and demand component. Check date, year, amount, instalment count, applied dates, outstanding basis, penalty treatment and effective coverage. Prefer an explicit regeneration or cancellation trail. With different demand IDs, require the documented predecessor-to-successor link. A date or amount match can suggest candidates only.

- Require one surviving verified demand for the obligation. Multiple discarded attempts may lead to one survivor only through a documented sequence for that same obligation. A split, merged or shifted obligation needs separate review.
- Trace the corresponding member demand, office and recovery records. Confirm the discarded row did not leave an incremental obligation, appropriation, recovery, penalty, coverage or GL effect. A legitimate recovery linked to the survivor must remain counted exactly once.
- If a demand has no supporting link, changed terms, multiple survivors or unresolved saved recovery, retain the hold. Never recreate an instalment or generate a replacement demand during readiness.
- Example RD ending 394 has a deleted 1 November 2020 demand and a 1 February 2021 settlement of ₹120,000 principal plus ₹3,900 interest. Proving the regenerated demand still leaves an allocation question on voucher ending 3585.

### 4.4 Prove cancellation and replacement of financial movements

Build a directed chain of original attempt → intermediate cancellations → surviving movement, or a separately evidenced cancellation with no replacement. Persist nothing during rehearsal. Process by stable identity, independently of query order.

1. **Identify candidates.** Compare the complete signed movement vector, member, instalment period or discharge, ledger, year, dates and payment reference. Same-day, equal-amount or nearby transactions are suggestions only. Never pick the first, nearest or highest ID. Match cross-date candidates only through evidence of the same business obligation.
2. **Prove cancellation.** Obtain original and cancellation authority, deleted or reversed header and leg status, receipt/payment instrument and cash, bank or payroll trace. Distinguish a void before realisation from a posted transaction subsequently reversed. For a reversal require complete, linked compensating entries and zero residual effect by account, ledger and component. Preserve the actual reversal history.
3. **Prove replacement.** Require a verified surviving voucher, valid year and balanced full header/legs under the applicable posting rules. Reconcile all member allocations, principal, interest, deductions, control legs and payment instrument. Verify one realised receipt or payout. Compare any changed batch composition line by line. Identical header totals alone do not suffice.
4. **Handle differences.** For a different day, document posting date, value date, intended instalment, financial year, maturity and interest consequences. For a changed amount or negative attempt require the original erroneous calculation, cancellation authority, corrected entitlement and evidence of actual settlement. Do not silently substitute a different date, year or amount.
5. **No replacement.** An unneeded extra demand or duplicate attempted receipt may have been voided. Require cancellation proof, no retained financial effect and independently complete contractual instalments or discharge. Otherwise hold. A missing genuine instalment cannot be treated as paid.
6. **Enforce uniqueness.** Reject cycles, orphaned edges, conflicting successors, reuse of an economic movement for unrelated originals, duplicate live claims, partial reversals and unsupported splits. Multiple attempts require a documented chain. Reconcile every relevant row before releasing the history reason.
7. **Recompute independently.** Trace the surviving instalment sequence, principal, interest, penalties and GL through closure and subsequent events. The review explains the stored balance. Any need to change actual financial amounts requires a separate authorised process.

Example RD ending 377 has a deleted ₹15,000 receipt on voucher ending 2961 and an active ₹15,000 receipt on 2962 dated 1 September 2020. Both headers total ₹1,421,834.13. Confirm one salary remittance and the correct instalment, then reconcile the 1 December payout of ₹180,000 principal and ₹5,850 interest.

## 5. Contractual entitlement is an independent gate

Check historical terms effective for the contract and settlement, original and revised maturity dates, actual qualifying instalments, arrears, foreclosure terms, deductions, previous interest releases and discharge. Use [RD refund §5.4](16-rd-refund.md#54-interest) as the comparison model only where the applicable historical terms support it. Do not retroactively impose today's rates or assume the voucher date is the contractual effective date.

For a standard fully funded maturity, reconcile instalment × term to verified receipts, principal returned to the outstanding principal, and contractual maturity less principal to supported total interest, tracing prior payments separately. Verify gross interest, tax or other deductions and net payment independently. A short, revised, transferred, renewed or prematurely closed contract needs its own calculation and documentary authority. A missing calculation is insufficient evidence of entitlement.

| RD suffix | Paid in 2023 | Contract maturity | Full interest INR |
|---|---|---|---:|
| 607 | 2 May | 4 May | 3,120 |
| 629 | 1 Aug | 2 Aug | 3,250 |
| 633 | 1 Sep | 2 Sep | 650 |
| 642 | 1 Dec | 2 Dec | 1,625 |

Keep all four (₹8,645) blocked without contemporaneous full-payout authority or a verified premature calculation supporting the amount. No one-day, two-day, holiday or batch grace period is implied. A genuine overpayment, short payment or difference in entitlement remains visible for separate accounting resolution. Do not offset it against another RD or accept a partial bridge to manufacture zero.

## 6. Allocation proof and shared vouchers

### 6.1 Two levels of reconciliation

First prove the full voucher is verified, balanced, correctly dated and mapped to the branch and financial year. Check all legs, including deleted or reversed siblings. They cannot supply spendable capacity. Block unexplained discrepancies. Then reconcile the mapped interest debit group by **branch, year, voucher, ledger and direction** against all source contributors, including balanced siblings, held accounts and previously accepted allocations. Keep receipts, principal, interest, penalties and loan income separate.

For each group require these exact identities, in INR.

```text
verified mapped debit = sum of all distinct contributing source payments
                      = accepted + pending review + held + already balanced
remaining capacity    = verified mapped debit − accepted − already balanced
                      = pending review + held
```

Use mutually exclusive amounts. Pending review includes supported unsigned referrals. Rejected, stale and unresolved amounts stay reserved in held. If the total itself cannot be established, mark the group invalid and block all dependent claims. Never treat an unresolved remainder as free capacity.

### 6.2 Allowed allocation shapes

| Shape | Required evidence |
|---|---|
| Individual leg | Unique valid debit, exact amount, matching available member and account references, source transaction and discharge. Member or account conflicts always block. A blank or default member ID supplies no proof. |
| Repeated equal amounts | An authenticated account-wise discharge, payment schedule or instrument must map each claimed source to a specific leg. Reviewer selection alone, row sequence and amount sorting cannot establish identity. |
| Genuine consolidated debit | Require the original approved split schedule for the entire leg, including held or balanced contributors. Give each allocation a unique ID, source key and positive amount. Sum of allocations must equal the debit. No source or portion can be consumed twice. |
| Other split or many-to-many relationship | Hold for separate specification and review. No inference by combining unrelated vouchers or distributing the residual pro rata. |

Keep one settlement recognition per RD and one active settlement source per eligible account under the 9a bridge. A multiple-payout history remains blocked until explicitly supported by a separately reviewed design. A consolidated leg shared by several accounts is different from multiple payouts on one account.

### 6.3 Deterministic reservations

Collect and validate the entire claim set before evaluating individual decisions. Reject all conflicting claimants, including conflicts with previously reserved portions. Never let iteration order decide the winner. Validate both the individual source and the sum of allocations against physical leg capacity. A consolidated debit needs an explicit schedule, never a general exception to duplicate-leg detection.

An independently supported member of a mixed group may proceed when the group balances, its own source and leg are uniquely proved, and the held remainder is fully isolated with no competing claim on its allocation. Preserve unresolved sibling reasons and amounts. If ambiguity extends to the candidate, the survivor or the total, hold every affected allocation. Changes to a group's inputs require dependent revalidation.

| Mixed group type | Groups | Supported RDs | Supported INR | Held RDs | Held INR |
|---|---:|---:|---:|---:|---:|
| History only on held siblings | 10 | 10 | 30,453 | 34 | 97,989 |
| Allocation issues with or without history | 16 | 33 | 94,074 | 73 | 178,983 |
| Early and history issues | 1 | 1 | 650 | 2 | 3,738 |
| **Total** | **27** | **44** | **125,177** | **109** | **280,710** |

These are subsets of §2, totalling ₹405,887. They add no extra cases.

- **Voucher ending 3338.** ₹8,151 = ₹1,950 for RD 381 on debit ending 12890 plus ₹5,850 and ₹351 held for history. Preserve ₹6,201.
- **Voucher ending 7669.** Five unique claims total ₹19,013 of ₹22,263. RDs 648 and 651 each need ₹1,625 on legs ending 33364 and 33370. Preserve both legs as an ambiguous pool of ₹3,250 until a schedule identifies each. Never decide by order.
- **Voucher ending 7208.** ₹650 on RD 627 matured on 1 August. Reserve ₹488 on RD 628 and ₹3,250 on early RD 629. The full mapped group is ₹4,388.

## 7. Proposed evidence contract and state transitions

### 7.1 Evidence inputs

Use the existing branch evidence envelope and read-only diagnostic inputs where possible. A future rehearsal may supply a separately authorised, restricted in-memory evidence bundle without creating or updating a registration. Keep diagnostic evidence distinct from official persisted decisions. The spreadsheets are review aids and never executable instructions. No new persistence or write endpoint is assumed. If durable decisions or reservations require schema changes, submit a separate PostgreSQL design for approval first.

Propose a branch-scoped `rd_history` evidence section with rule version `41a-9b-rd-v1`. Keep existing `reconciliation` settlement keys (`settlement/RD/{account}/{rowId}`) and link each affected RD decision to its current 9b proof. Preserve 9a history for audit. Do not globally replace `41a-9a.2-v1` for unrelated evidence. An old approval alone cannot satisfy a new RD gate.

| Record | Mandatory content |
|---|---|
| Snapshot | Branch, as-of date, diagnostic status, product, rule and extractor versions, source manifest, stable digest and evidence owner |
| History item | Immutable case ID, account, member, scheme, original source ID and signed values, row kind, period, original and surviving dates, demand IDs, candidate and selected successor IDs, sequence, reason codes, cancellation and instrument references |
| Disposition | One of `regenerated-demand`, `cancelled-reissued`, `cancelled-no-effect`, `reversed-replaced` or `unexplained`. Record the proof of net effect, changed-term explanation and outstanding issues. Unexplained blocks acceptance. |
| Entitlement | Verified contract and rule references, term, instalments, principal, maturity, effective settlement day, premature authority where needed, calculation, paid amount, signed difference and evidence of final discharge |
| Group and allocations | Full group and leg keys, physical debit, schedule ID and version, source-to-portion identities, reserved balances, allocation evidence, membership and group fingerprint |
| Review event | Immutable event ID, subject key and fingerprint, prior event reference, branch, as-of, version, positive original payment amount for the settlement decision, decision, reason, evidence references, Maker and independent Checker IDs with UTC timestamps |
| Settlement result | Original and effective reasons, row findings, selected evidence IDs, raw calculated and settled amounts, original unpaid, proposed and accepted signed differences separately, opening, independent ledger result and dependent review state |

Dates use ISO 8601, IDs remain exact, monetary values use canonical decimal text and evidence references identify immutable document versions. Preserve original representations separately. Reject unknown versions, malformed input, empty evidence, missing required references, cross-branch records, duplicate identities, conflicting histories, future review times, out-of-order decisions or identical reviewers. A case reference must lead to verifiable evidence, not merely a nonempty note.

### 7.2 Evaluation order and invalidation

1. Freeze inputs and validate completeness. Compare to 9a. Build and classify original history independently of user decisions.
2. Recompute the active balance and verify the original cancellation, regeneration and replacement evidence. Evaluate contractual entitlement independently. Retain simultaneous failures, including `unexplained-cancellation`, `demand-conflict`, `replacement-conflict`, `later-activity`, `early-entitlement`, `ambiguous-leg`, `group-mismatch` and `fractional-source`. Keep original 9a reasons for comparison.
3. Build the group and reservations across all sources. Compute stable fingerprints over sorted source IDs, signed amounts, dates, statuses, deleted and active rows, contracts, demand links, all relevant voucher families, evidence document digests, entitlement and allocation schedules. Bind branch, snapshot boundary and rule version. Exclude elapsed time, display order and the decision's own fingerprint. Separate the immutable allocation schedule from review events to avoid circular hashes.
4. Validate append-only reviews against those fingerprints. A changed master, new cancellation, altered allocation, missing source, changed date or rule, revoked document or reopened RD invalidates affected reviews, group reservations and dependent opening totals. Retain the old events. Rebuild reservations before reconsideration. Unrelated groups retain their independently valid evidence.
5. Return `unresolved` for incomplete proof, `proposed` for eligible unsigned cases, `accepted` only after valid independent acceptance, `rejected` for explicit rejection and `stale` for invalidated reviews. Preserve `balanced` contributors at zero difference. A proposed, rejected, missing or stale review cannot reduce the reported liability or release a held amount. Accepting one history explanation never automatically accepts a settlement.

### 7.3 Opening bridge

For the 9a missing-calculation RD path require exact paise amounts, zero recorded calculation, positive supported payment, no other unexplained settlement, no unresolved penalty or precision exception, and a matching independent term ledger. Keep the review amount positive and the raw and accepted signs explicit.

```text
raw unpaid           = recorded calculated − recorded settled
proposed difference  = −raw unpaid when fully supported
accepted difference  = −raw unpaid only for a valid accepted decision, otherwise 0
reconciled opening   = raw unpaid + accepted difference
```

For ₹5,850 paid with zero calculation, the raw balance stays −₹5,850 until acceptance. Only an accepted +₹5,850 produces zero opening. Require the independent control to agree with raw before applying the difference. Consume each decision once against the same branch, RD, member and ordinary head. A non-zero reconciled opening, missing control, unmatched decision, open account or genuine excess remains blocked. Do not create an earning, cash receipt, GL entry, refund, write-off or payment. Leave historical statements, source rows and original schedules unchanged.

## 8. Ten exceptional movements requiring individual evidence

All ten original voucher headers were marked deleted. The table uses suffixes for review cross-reference. Amounts and dates identify regression scenarios, never automatic authorisation. Compare full keys in the protected evidence. For each row require cancellation, independent proof of payment or non-realisation, correct instalment or maturity, allocation and final ledger reconciliation.

| RD | Deleted event and voucher suffix | Candidate evidence and required disposition |
|---|---|---|
| 495 | 1 Jan 2021 receipt ₹3,000 · 3589 | Compare 30 Dec 2020 receipt 3462 with the January payroll schedule. Earlier receipt is a candidate only. Resolve the separate allocation flag. |
| 500 | 26 Mar 2021 receipt ₹10,000 · 3765 | Map realised instalments on 15 Feb, 4 Mar and 16 Apr to contractual months. Do not choose March by proximity. |
| 516 | 1 Mar 2022 payout ₹102,000 and interest −₹25,786 · 5317 | Enhanced investigation below. |
| 528 | 4 May 2022 receipt ₹8,000 · 5641 | Check twelve realised ₹8,000 instalments and possible extra demand before the 10 May payout of ₹96,000 + ₹2,340 on 5673. The payout is not a replacement receipt. |
| 605 | 15 Jun 2022 receipt ₹35,000 · 5844 | Compare 16 Jun voucher 5846 to the remittance, effective date and intended month. |
| 636 | 2 Nov 2023 payout ₹240,000 + ₹6,500 · 7459 | 3 Nov 7463. Require separate identification from RD 638. |
| 637 | 2 Nov 2023 payout ₹15,600 + ₹423 · 7459 | 3 Nov 7463. Verify actual discharge and revised date. |
| 638 | 2 Nov 2023 payout ₹240,000 + ₹6,500 · 7459 | 3 Nov 7463. Resolve the second equal debit independently. |
| 639 | 2 Nov 2023 payout ₹90,000 + ₹2,438 · 7459 | 3 Nov 7463. Verify the fourth payment and entire batch. |
| 709 | 4 Dec 2024 receipt ₹5,000 · 8452 | Check twelve realised ₹5,000 instalments and any extra demand before 13 Dec payout ₹60,000 + ₹1,625 on 8481. |

**RD 516.** Inspect all three 1 March attempts. Deleted 5317 contains negative interest. Deleted 5318 and active 5320 each show ₹102,000 and ₹2,486. Verify twelve ₹8,500 receipts, original error, both cancellations, settlement calculation, payment instrument, bank or cash movement and expense ledger. Require proof of a single ₹104,486 payout. Neither the second deleted attempt nor the negative attempt can supply opening interest. The second deleted attempt also appears among the 103 amount matches, illustrating why row counts cannot be treated as independent accounts.

**Batch 7459 → 7463.** Four RDs total ₹585,600 principal and ₹15,861 interest, hence ₹601,461 discharge. The surviving voucher's mapped interest includes a separate supported ₹1,625, bringing that interest group to ₹17,486. Preserve the latter allocation. Do not compare the four-account discharge total with the interest-only leg total.

## 9. Delivery sequence and reporting

| Phase | Proposed work | Exit evidence |
|---|---|---|
| 9b.1 | Read-only extractor and reason decomposition | Complete raw 9a comparison, history and voucher families, missing-source checks and row/identity totals. No new accepted differences. |
| 9b.2 | Demand, cancellation, reversal and replacement proof | Deterministic candidate chains, no-effect cases and exceptional row register. Every unresolved row retains a reason and evidence request. |
| 9b.3 | Contract checks, allocation schedules, reservations and review validation | Independent entitlement and allocation outcomes, stale-event handling and signed opening simulation. No automatic approvals. |
| 9b.4 | Independent comparison and repeated shadow rehearsal | Two identical reports on unchanged inputs, reconciled source and group totals, blocked cases and unchanged branch controls. |

Produce a restricted review export with one row per history item, one per allocation, one per group and one per RD decision. Provide cross-references between them. Show old and new states, suggested links versus verified links, reason changes, individual blockers, evidence owner, separately summed payable amounts and residuals. Include unchanged and disappeared sources. Show how many cases would become eligible **if** evidence were supplied separately from verified outcomes. Never assume a target clearance count.

RD Operations supplies contracts, instalments and discharges. Recovery supplies demand and payroll evidence. Accounts verifies instruments, GL and signed differences. The data owner validates source identities and cancellation lineage. Independent Checker and audit verify the resulting decisions. IT supplies reproducible read-only runs. Escalate genuine financial discrepancies through the separately authorised Maker–Checker workflow.

## 10. Acceptance tests

Use synthetic fixtures before restricted snapshot comparison. Perturb one condition at a time and assert reason codes, state, allocation ownership, signed difference and opening. Tests below describe future work.

| ID | Scenario | Required result |
|---|---|---|
| 9B-01 | Unchanged baseline, no signed decisions | Reproduce §2 and mixed-group controls, report the four early holds separately from the 153 legacy proposals. No inferred acceptance. |
| 9B-02 | One cancelled demand, identical verified successor, no other effect and complete documentary chain | Resolve that history item only. Removing the evidence restores the hold. |
| 9B-03 | Demand shifted to another month, altered assessment, two survivors, duplicate saved recovery or retained coverage | Block demand conflict even if total principal is correct. |
| 9B-04 | Deleted row has zero principal but interest, penalty or applied-date effect | No demand-only shortcut. Require financial or coverage resolution. |
| 9B-05 | RD 377 pattern with full proof, then identical header totals but a different member allocation | First case can proceed to proposal. Second fails. No double receipt. |
| 9B-06 | RD 605 next-day reissue and RD 495 earlier receipt | Exact period and economic link required in both directions. An adjacent date alone fails. |
| 9B-07 | RD 500 has several plausible instalments | No nearest-date selection. Require remittance mapping. |
| 9B-08 | RD 528 or 709 extra cancelled receipt | Require complete instalments and no realised extra receipt. A missing instalment or unapplied bank receipt blocks. |
| 9B-09 | RD 516 negative attempt and two later attempts | Block absent enhanced evidence. With verified chain use one ₹2,486 payment only. Never include −₹25,786 as an adjustment. |
| 9B-10 | Reversal without offset, cyclic history, dangling link, duplicate survivor or changed year with no proof | Block every affected source. An explicitly proved full reversal must have zero retained effect. |
| 9B-11 | Batch 7459/7463 | Preserve ₹1,625, reconcile ₹15,861 held interest, block both ₹6,500 claims lacking distinct evidence. |
| 9B-12 | Equal debit pair on 7669 with absent mapping, then authenticated split | Hold ₹3,250 first. With valid mapping each confirmed source claims its own entry once. Retain the independent ₹19,013. |
| 9B-13 | Consolidated debit with balanced siblings, duplicate portion ID, missing contributor or over-allocation | Only a complete, exact, unique split can pass. Reject conflicting claims regardless of ordering. |
| 9B-14 | Wrong member, branch, ledger, financial year, debit direction, deleted leg or unbalanced active voucher | Fail the affected claim or entire invalid group. No fallback by amount. |
| 9B-15 | RD 627 matures on time, RD 629 is early on the same voucher | Keep ₹650 independently reviewable and ₹3,738 reserved. Hold all four early RDs without contract proof. |
| 9B-16 | Early authority supplied but recalculation differs or payment after revised maturity is unsupported | Require actual entitlement. Preserve the discrepancy and block a forced zero. |
| 9B-17 | One RD has both history and allocation flags | Clear either independently. Neither alone authorises a difference. |
| 9B-18 | Missing, malformed or conflicting evidence, duplicate approver, reversed timestamps or wrong rule version | No new accepted amount. Report invalid or stale evidence and preserve prior history. |
| 9B-19 | Change a source, later activity, sibling allocation, document digest, contract, branch date or reopened status after acceptance | Invalidate affected reviews and downstream totals, including disappeared sources. Reordering identical input leaves results unchanged. |
| 9B-20 | Signed zero-opening case, then duplicate settlement, nonzero principal, penalty, sub-paise input or independent ledger mismatch | Only the complete valid case qualifies once. Retain the others as blockers. |
| 9B-21 | Unrelated 11005, FD, loan, precision, active RD 615 and PCARDB controls | Existing outcomes unchanged. No broad exemption or adoption of a historical rate. |
| 9B-22 | Two unchanged read-only runs and a run against enabled or wrong database scope | Identical normalised results excluding timing, no writes. Refuse unsafe scope before evaluation. |

## 11. Completion boundary

For any later authorised test, use the [Phase 9 read-only safeguards](41a-cutover-checks.md) and compare branch state, voucher, ledger, demand, payment, coverage, opening and event identities before and after. Roll back the read-only snapshot. Do not allocate sequences, stage transactions, open a day or enrol a branch. Store restricted evidence separately from source control.

A successful Phase 9b review means every source has a reproducible disposition and remaining holds are visible. An unresolved, rejected, stale or unsigned required settlement still blocks cutover. Full readiness requires the remaining Phase 9a controls and independent sign-offs. Activation always requires separate explicit authority.

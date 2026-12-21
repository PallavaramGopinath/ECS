# 41a · Phase 9a — Reconciliation refinement

**Decisions R1–R11 approved · 20 December 2026 · ECS only · Both branches blocked**

Companion to [41a §§2, 5–11](41a-day-end-interest-and-demand-technical.md), the [PostgreSQL safeguards](41a-day-end-interest-and-demand-technical.sql) and the [Phase 9 rehearsal](41a-cutover-checks.md). Decisions A–H remain in force. The project owner approved all eleven Phase 9a decisions as recommended on 20 December 2026. Section 5 records the approved rules and evidence requirements. Section 9 illustrates each rule.

**Approval scope.** These decisions establish the business rules for implementation. Individual classifications, settlement exceptions, precision adjustments, refunds, transfers, corrections and waivers still require the applicable evidence and authorisation. No schema change, opening import, posting, enrolment or branch activation is authorised by this approval.

## 1. Purpose and baseline

Phase 9a must distinguish checker defects, historical settlements, precision warnings, missing evidence and genuine financial differences. Every source balance must remain traceable, including a balance excluded from future accrual. A successful rehearsal never enables a branch.

The investigation used read-only snapshots of `ecs_test`. Treat these figures as regression examples. Recompute them for each new snapshot. Never encode branch, scheme, account or voucher IDs as exemptions.

| Observed control | 11005 | 1429 |
| --- | ---: | ---: |
| Last closed day | 22 Oct 2026 | 12 Nov 2026 |
| Next scheduled day, diagnostic only | 23 Oct 2026 | 13 Nov 2026 |
| Provisional ordinary loan / penal loan / member deposit / RD heads | 6,260 / 3,979 / 2,624 / 0 | 6,206 / 6,187 / 2,134 / 38 |
| Total provisional heads | 12,863 | 14,565 |
| Reviewed openings | 0 | 0 |
| Mapping flags | 1,152 | 19 |
| Outside inventory | 4 penal loans | 332 deposits and 1 loan |
| Active registration / open business day / saved annual schedule | None | None |

Counts overlap. For example, the four 11005 penal balances appear in both the rule and inventory checks. Do not subtract flags from provisional counts to derive `expected_heads`. A missing registration differs from a registered disabled branch.

## 2. Corrections to the application

### 2.1 Classify products before counting streams

Use a shared, effective-dated classification for inventory, shadow planning, Day End, demand, recovery, enquiries, reports and annual reconciliation. Apply it independently to ordinary and penal heads. Require a branch, product, scheme, direction, validity interval, source rule, reviewer and evidence reference. Account-specific exceptions require an explicit scope and reason.

| Treatment | Required behaviour |
| --- | --- |
| Accruing | Validate ledger, contractual rules, rate history, dates, rounding anchor and coverage. Include in the daily plan. |
| Non-interest-bearing | Preserve principal, instalments and independently applicable penalties. Omit only the approved interest head from accrual and its interest-ledger requirement. |
| Collection-only | Carry supported unpaid historical dues with their original dates and allocation priority. Allow settlement once. No fresh earnings. |
| Historically settled | Retain the original ledger and approved reconciliation under §3. Exclude from live opening and re-accrual. |
| Separate product | Identify the actual calculator, direction and ledger or record an approved non-interest classification. |
| Unresolved | Retain the signed amount and block readiness. Show the failed check and evidence required. |

A zero current rate, inactive master, branch-zero ledger ID or closed flag alone proves none of these treatments. Confirm contract terms, historical activity, outstanding amounts and scheduled changes. A temporary interest holiday on an interest-bearing product still requires coverage. Revalidate when rates or classifications change. Missing principal mappings always block.

- **11005** — Review Surety Relief Fund scheme 3, with 1,150 flags, a zero rate and no calculated or paid interest in 157,680 active rows. Festival Advance and Staff EPF Advance add one flag each.
- **1429** — Review 19 Staff Festival Advance accounts. The flagged advances on both branches have zero ordinary and penal rates and no recorded interest. Preserve principal servicing, including the ₹438,750 Staff EPF Advance balance.
- **Member ledgers** — Review share capital and dividend on 11005 and share capital on 1429 as dividend activity. Reconcile the two 1429 savings ledgers with the inactive savings scheme before classifying them. A label or ledger-wide exclusion must never hide mixed activity.

Inventory must start from both masters and independently grouped verified ledger rows, including closed accounts, missing masters, payments without calculations, penalty-only activity and non-salary loans. Identify every head by branch, product, member, account or scheme, head and direction. Retain one case with all applicable reasons per identity and source period. Link shared evidence across cases without counting its money twice.

Report separately the counts requiring streams, collection-only positions, approved exclusions and unresolved positions. Compare exact key sets as well as counts. Count every required persisted stream exactly once in `expected_heads`. If the current planner or SQL cannot represent a collection-only position safely, keep it blocked pending a separately reviewed implementation.

### 2.2 Separate historical comparison from new demand validation

In `EcsShadowDayEnd.WindowsAsync`, partition saved lines by origin and purpose before applying [recovery rules](13-ecs-recovery-appropriation.md). Keep `EcsDemandHandler.Totals` strict for newly generated demand.

1. Validate historical demand components for L, D, R and S. Calculate gross, stopped exclusions and salary separately. Preserve the original calculation version and any restricted amounts.
2. Reconcile recovery-only A and B rows separately against the applicable recovery rules, collection totals and vouchers. Reject unexplained types or recovery-only rows carrying original demand. Never add advances to original salary demand.
3. Permit a historical zero line only where the stopped flag, zero components, zero total and zero collection agree. Report it separately. A missing field, an unexplained zero or a nonzero mismatch blocks comparison.
4. Compare saved demand and realised recovery independently. Keep original, revised, projected and actual amounts distinct. Never change a historical row to make the checker pass.

**Regression cases.** Demand `110050000148` has one A row with ₹6,889 collected and zero demand. Demand `14290000093` has 14 A rows with ₹96,543 collected and two stopped zero-value L rows. Positive components reconciled in the investigation. These controls do not prove that a new final demand would be identical.

### 2.3 Detect period collisions before planning

Distinguish a posted legacy demand covering the target month from an unposted calculation, valid preliminary version, verified zero outcome or duplicate. Report master ID, due period, posting status, verified ledger dates, office statuses and voucher links. Use the [Maker and Checker recovery history](13a-ecs-recovery-appropriation-modifications.md) when interpreting different transaction and voucher dates.

| Branch | Already posted | Recovery at investigation | Required handling |
| --- | --- | --- | --- |
| 11005 | `110050000156`, due 1 Nov 2026, ₹14,130,243 | 0 of 3 offices saved | Preserve the 518 loan demand entries and resolve all three offices. |
| 1429 | `14290000097`, due 1 Dec 2026, ₹5,494,197 | 3 of 9 saved, ₹5,035,467 collected, ₹458,730 outstanding | Preserve the three verified vouchers and 530 loan receipt rows. Resolve six offices without replaying saved collections. |

The 1429 vouchers `14290010149`, `14290010150` and `14290010151` are dated 13 Nov 2026. Their loan receipts are dated 1 Dec 2026. Keep the voucher and effective-date views separate. Exclude future transactions from earlier balances while reserving their demand and coverage links against duplicate processing.

Complete legacy recovery or document an authorised nil outcome through the existing workflow. Reconcile each covered period and identify the first eligible successor cycle. Do not delete a posted master, deactivate valid office rows, reopen saved offices, move dates or use a maximum date stamp to bypass the collision.

## 3. Historical settlement recognition

### 3.1 Evidence and matching

A candidate must have a closed account, zero principal, verified non-deleted settlement rows, a supported entitlement, a verified balanced voucher and the correct branch, year, account, direction and ledger mapping. Check reversals, refunds, transfers, later postings and earlier adjustments. A missing calculation with a payment is a candidate for investigation, never automatic proof of settlement.

Group all legs by branch, voucher, financial year, mapped ledger and direction. Include every contributing account, even those already balanced. Reconcile each source allocation and the complete group against the appropriate debit or credit. Prohibit repeated consumption of a voucher leg, allocation across unrelated accounts and netting payments against collections. Block ambiguous, partial, unmatched or reversed evidence. A balanced voucher alone cannot establish member entitlement.

| Investigated population | Control evidence | Approved treatment subject to evidence |
| --- | --- | --- |
| 1429, 331 closed RDs | ₹809,229 paid, zero recorded calculations, all 89 grouped voucher payments matched | Accept individually supported legacy closures after review. |
| 1429, closed FD `14290000047` | ₹9,518 paid. Voucher `14290000549` includes ₹3,291 for `14290000112`, giving ₹12,809 | Allocate both legs. Recognise only ₹9,518 against the exceptional FD. |
| 1429, closed loan `14290001338` | ₹400,000 principal settled. Voucher `14290000957` credits ₹11,923 to FD loan interest income. The loan collection field is zero. | Accept the linked historical collection after review. Do not collect it again. |

### 3.2 Reconciliation bridge

Show raw calculated, raw settled, raw unpaid, signed evidence-backed difference and accepted opening separately. Compute raw unpaid as calculated less settled. Accepted opening equals raw unpaid plus approved differences. A settled classification requires exactly zero accepted opening.

- The closed deposits show −₹818,747 raw unpaid and would require a documented +₹818,747 reconciliation difference.
- The closed loan shows +₹11,923 raw unpaid and would require a documented −₹11,923 difference.

Keep these entries in the reconciliation report only. They create no earnings, recovery, expense, allocation, voucher or GL movement. Historical statements and snapshots retain their original figures. Reconcile raw and accepted totals separately per product, head and direction. Never offset genuine member credits against these differences.

## 4. Precision safeguards

The [41a SQL](41a-day-end-interest-and-demand-technical.sql) limits its tolerance to pinned, settled historical demand values. It explicitly excludes ledger amounts and aggregate totals. Preserve that boundary.

| Population | Observed evidence | Approved handling |
| --- | --- | --- |
| 1429 historical demand | 121 field values, 74 details, 25 demands. Largest deviation ₹0.0000000001 | Verify the frozen ID, field, original value and settled status. Require `legacy_precision_review` and keep the warning trail. |
| 1429 loan interest | Four apparent credits below one paise | Preserve round-trip source values and compare with original authorised collections. |
| 1429 thrift principal | Ten negative balances totalling approximately −₹0.000000000059 | Trace each underlying receipt and payment before any opening treatment. |

For ledger diagnosis, read each original floating-point value through a round-trip-safe conversion equivalent to `ecs41_decimal`. Compare the raw value with the authorised paise amount before summing. Show source row ID, column, original, candidate, signed difference and evidence. R3 permits normalisation of an individually verified legacy value for opening reconciliation only when its absolute difference from the documented paise amount is at most **₹0.000000001 per source value**. Eligibility requires both the numerical test and independent approval of the source evidence. Retain the original value, normalised value and signed difference. No automatic rounding is allowed.

Example — a calculation of ₹25,653 and a collection of ₹25,653.000000000001 produce a raw credit of ₹0.000000000001. Retain that credit until the source and treatment are approved. A ₹1 credit always falls outside this rule.

Implement ledger treatment separately from the existing SQL demand safeguard. Freeze eligible ledger sources by branch, account, row, field and original value. Each exception requires individual approval and a reviewed implementation that reconciles raw ledger, accepted opening and subsequent daily balances consistently. Until then these cases block. A changed value, missing source, larger difference, unsupported precision or unapproved aggregate fails. Never extend tolerance to new writes, contractual rounding inputs, projected amounts, live settlements, unsettled demands or totals. Never edit the original amount.

## 5. Approved decisions for accounting and operations

All eleven rules below are **approved**. The named owners remain responsible for verifying each affected case before accepting its opening treatment.

| ID | Decision and owner | Approved rule and required evidence |
| --- | --- | --- |
| R1 | Scheme owners and accounting — non-interest products | Exempt only verified non-interest-bearing heads. Confirm the §2.1 candidates by effective period, ordinary and penal terms, rate changes and actual activity. Retain principal mappings. |
| R2 | Accounting and independent Checker — historical settlements | Recognise verified settlements without reposting or rewriting history. Review the §3 matched populations and voucher allocations. Accept only supported closures. Refer exceptions individually. |
| R3 | Accounting and data owner — precision | Apply §4 to individually verified legacy values only. Keep the demand review separate from approval of the 14 flagged ledger cases. |
| R4 | 11005 loan operations — four interest credits of ₹15,214 | Preserve genuine credits separately until resolved. Review loans `110050000228` ₹227, `110050003306` ₹1, `110050003718` ₹7,476 and `110050003719` ₹7,510. The last two also have principal credits of ₹8,000 and ₹7,500. Compare 1 Aug 2021 salary receipts with 9 Aug settlement voucher `110050006542`. Repeated recovery is suspected. Trace refunds and transfers before deciding liability. |
| R5 | 11005 deposit operations — six thrift credits | Trace ₹4,051 calculated against ₹22,249 paid, a ₹18,198 difference. Obtain closure worksheets and payment evidence. Apply R2 only where entitlement is verified. Investigate any excess payment separately. |
| R6 | Both branches — deposit penalty credits | Investigate ₹11 across two 11005 accounts and ₹3 on one 1429 account. Keep each credit separate from ordinary interest. Any refund, adjustment or small-value write-off requires its own authorisation. |
| R7 | 11005 scheme owners — historical penal balances | Review Education and Flood loans `110050000820` +₹1, `110050001171` −₹1, `110050005901` +₹210 and `110050006245` +₹3. Confirm historically effective rules against current PI application 1. Preserve valid dues as collection-only. Refer invalid assessments for authorised correction. |
| R8 | Both branches’ savings and dividend owners — product scope | Keep dividends in the dividend process. Use one verified accounting source per savings balance. Trace inactive savings scheme `1429000004`, two opening accounts, ₹1,692 principal and ₹52 interest. Establish transfer links to member savings or reconstruct contractual terms. Document the five member-ledger classifications across both branches. |
| R9 | 1429 RD operations — short-paid RD `14290000615` | ₹500 monthly, ₹1,500 received, 12-month contract from 1 Jan 2017, matured 1 Jan 2018. Block automatic calculation until settlement is established or the approved three-month rate effective at value date is verified. The earliest matching band starts 1 Mar 2017. Do not substitute that rate or the full-term 6%. |
| R10 | Both branch managers — transition cycle | Transition each branch independently. Preserve existing demands and recoveries, resolve §2.3 outstanding offices, approve the last legacy coverage and first new cycle, confirm writer shutdown and identify the actual open business day. |
| R11 | Product owners and audit — opening rules and annual evidence | Require reviewed openings for every eligible head and all four §7 rehearsals before activation. Verify member deposit balance basis, rate history, qualifying dates, credit frequency, day basis, precision and closure rules. Obtain historical annual controls or approve a documented restored rehearsal. |

For every genuine excess or shortfall, retain its sign and owner. Any refund, transfer, recovery or correction follows a separately authorised Maker and Checker process under 41a §10 with original and correcting references. Never silently floor a credit to zero.

## 6. Implementation and evidence contract

| Component | Implementation responsibility |
| --- | --- |
| `EcsCutoverRepository` and existing product repositories | Read consistent branch-scoped sources, including verified transactions, closed masters, applied dates, rate history, voucher legs and reversals. Keep source IDs and full precision. |
| `EcsCutoverHandler` and `EcsCutoverReadiness` | Classify and deduplicate cases, verify allocations and evidence, reconcile independent controls, compute required stream identities and block unreviewed differences. |
| `EcsShadowDayEnd` and `EcsDemandHandler` | Separate historical comparison from production validation. Reuse the production planner for reviewed openings. Keep accrual, projection, demand and settlement totals separate. |
| Daily planners, reports, DCB and enquiries | Apply the same approved classifications and opening bridge. Preserve original ledger figures and separate due, overdue, unreleased and credit amounts. |
| [Read-only harness](41a-cutover-checks.cs) | Assert expected outcomes per scenario, identify missing evidence and report execution success separately from readiness. |

Each case records the branch and as-of date, source key and period, reason codes, raw and accepted amounts, evidence references, allocation IDs and amounts, rule version, preparer, independent reviewer, timestamps and decision. Use separate states for unresolved, proposed, accepted, rejected and stale. Revalidate source values, status, dates, reversals, rule versions and allocations on rerun. Any change invalidates the affected acceptance and downstream totals. Retain prior evidence for audit.

Use the existing branch evidence and coverage inputs where sufficient. If durable per-case allocation or approval history needs new structures, specify a separately reviewed PostgreSQL companion before implementation. No blanket exclusion list, schema change or SQL execution is part of this specification update. Restrict member-level output to authorised reviewers and keep it outside version control.

## 7. Rehearsal and exit criteria

1. Repeat the inventory in a clean, read-only repeatable-read or serializable transaction. Check the intended database, ECS branch and disabled state. Do not take a production writer lock, stage changes, allocate sequences, open a day or create a voucher.
2. Use the actual branch business day. Without exactly one open day, display the next scheduled candidate for diagnosis only and return blocked. Check calendar continuity, holidays, financial years, prior recoveries and future-dated demand permission.
3. Reconcile verified calculations less settlements to independent controls. Each opening needs its source IDs, reviewer, first uncovered date, rounding anchor, exact cumulative input, posted target and unpaid periods. Inclusive dates advance one day. Exclusive dates do not advance. A contractual release date needs a separately verified coverage boundary. Reject gaps, overlaps and ambiguous histories.
4. Verify opening unpaid equals due plus unreleased, with overdue a subset of due. Preserve signed credits separately. Reconcile each daily closing to opening plus earnings plus signed corrections less settlements. Reject a missing stream, unexpected stream, duplicate allocation, or unmatched balance even when branch totals net to zero.
5. Run ordinary, month-end, March and opening April cases using reviewed openings. Compare per-account figures, separate payable and receivable totals, projected demand, exclusion totals, salary, settlement dates and annual figures. Carry the March closing into April exactly once. Missing evidence produces a blocked or incomplete result. No eligible data requires positive evidence of a verified zero.
6. The 42,842 historical loan comparisons are isolated interval checks. They cannot validate cumulative opening carry. Neither branch had an archived annual schedule. Branch 1429 also lacked a completed March. Use a reviewed restored copy for missing periods. Synthetic tests demonstrate logic only and cannot certify branch history.
7. Report counts, exceptions, elapsed time, before and after controls and source version. Repeat with identical inputs and compare deterministic financial results. Confirm no operational writes. Rehearse backup and restore, rollback, lock contention and the operating window separately under 41a §11.

Readiness requires all mandatory comparisons complete, all evidence current, all blocking cases resolved, exact independent key and monetary reconciliation, sign-off and a verified single-writer transition plan. A successful test process or empty plan cannot satisfy these gates. Activation requires a separate explicit decision for each branch.

## 8. Additional acceptance tests

These tests supplement [41a §11](41a-day-end-interest-and-demand-technical.md).

| ID | Scenario | Required result |
| --- | --- | --- |
| 9A-01 | Same local account IDs in two branches and a non-ECS control | No evidence crosses branches. Existing non-ECS behaviour is unchanged. |
| 9A-02 | Four 11005 penal balances raised by two checks | Four cases retain both reasons. No duplicated amount. |
| 9A-03 | Approved zero-interest scheme, missing principal GL, temporary zero rate and later positive rate | Only the eligible interest head is exempt. Principal errors and missing future rules block. |
| 9A-04 | Valid historical penalty on a now non-penal scheme | Carry due once, collect once and create no further penal earnings. Preserve a negative balance for review. |
| 9A-05 | Historical advance and stopped zero lines in §2.2 | Separate recovery totals. Positive components match. Malformed active zero lines and invalid new demand still fail. |
| 9A-06 | Both posted demands in §2.3 | Detect collision and saved offices. Preserve vouchers, exclude future transactions until effective and prevent duplicate demand or interest. |
| 9A-07 | 331 RD settlements over 89 vouchers | Verified allocation total ₹809,229. Approved accounts have zero opening and no new expense. |
| 9A-08 | Shared FD voucher | ₹9,518 + ₹3,291 = ₹12,809. Reject reuse, missing sibling, wrong ledger, wrong branch, partial match or reversal. |
| 9A-09 | Settled FD loan | ₹11,923 recognised only with approved collection evidence. No new income or recovery. |
| 9A-10 | Pinned warning, edited source, unapproved ledger residue, exact threshold and above-threshold values | Accept only the authorised population. Retain raw values. Block changed inputs, aggregate masking and any tolerance on new entries. |
| 9A-11 | ₹1 loan credit, larger principal and interest credits, thrift and penalty credits | Report each signed amount. No netting, waiver or automatic journal. |
| 9A-12 | Missing historical RD band and inactive savings scheme | Block until evidence resolves the applicable rate, transfer or settlement. Never default a missing rate to zero. |
| 9A-13 | Equal head counts with swapped identities, missing or stale approvals | Exact key or evidence comparison fails. Reopening a settled account invalidates its exclusion. |
| 9A-14 | Missing day, unavailable March, missing schedule or partial member calculation | Each affected window reports incomplete. The branch stays blocked. |
| 9A-15 | Holiday 31 March, release 1 April and later payment | Reconcile earnings through 31 March once. April release changes due only. Later payment preserves the annual snapshot. |
| 9A-16 | Two read-only runs, then one changed voucher or rule | First two financial results agree with no writes. Changed evidence becomes stale and blocks dependent results. |

## 9. Practical examples from the approval walkthrough

The historical observations below come from the Phase 9 investigation. Illustrative rates, dates and outcomes do not establish contractual terms, refund entitlements or cutover dates.

### R1 — Interest-free staff advance

A ₹50,000 advance repayable in ten ₹5,000 instalments at a verified 0% earns ₹0 daily. Recover ₹50,000 principal and retain its principal ledger. No dummy ordinary interest ledger is needed. Check penalties separately. A loan normally carrying 12% that temporarily receives a 0% concession retains its interest configuration and coverage.

### R2 — Recognising a paid RD

An RD holder received ₹63,000 at maturity, comprising ₹60,000 principal and ₹3,000 interest. The legacy deposit ledger shows zero calculated and ₹3,000 paid. After confirming entitlement, closure and the voucher allocation, show the following bridge.

| Measure | Amount |
| --- | ---: |
| Raw unpaid interest | −₹3,000 |
| Approved historical reconciliation difference | +₹3,000 |
| Accepted opening unpaid | ₹0 |
| New expense or voucher | ₹0 |

For the actual shared FD voucher in §3, check both ₹9,518 and ₹3,291 against ₹12,809. Only ₹9,518 belongs to the exceptional account. Apply the opposite sign to the verified ₹11,923 loan collection in §3.2.

### R3 — A fractional residue and a real credit

Loan `14290001251` shows ₹25,653.000000000000 calculated and ₹25,653.000000000001 collected. If the original collection was authorised for ₹25,653.00 and the frozen evidence passes §4, accept ₹0 outstanding and retain the raw −₹0.000000000001 and its signed reconciliation difference.

| Absolute difference per original value | Treatment |
| ---: | --- |
| ₹0.000000000001 or ₹0.0000000001 | Eligible for evidence review |
| ₹0.000000001 | At the inclusive limit. Still requires approval. |
| ₹0.00000001 | Outside the limit. Investigate. |
| ₹0.01 or ₹1 | Monetary difference. Resolve through accounting. |

### R4 — Salary recovery before loan settlement

On 1 Aug 2021, loan `110050003718` had a salary recovery of ₹8,000 principal and ₹7,476 interest. The subsequent 9 Aug settlement left credits equal to that ₹15,476. Check whether the settlement omitted the earlier recovery and whether a later refund or transfer cleared it. Preserve both components until resolved.

Across all four cases, ₹15,500 principal plus ₹15,214 interest gives **₹30,714 under investigation**. The society must establish each member’s actual entitlement before authorising payment.

### R5 — Two explanations for a thrift deposit difference

A settlement shows ₹1,785 calculated and ₹2,800 paid. If the rate history, balances and closure worksheet establish ₹2,800 entitlement, recognise the missing ₹1,015 calculation through the R2 bridge. If entitlement was ₹1,785, investigate the ₹1,015 as a possible excess payment. A payment voucher alone cannot distinguish these outcomes.

### R6 — Keep penalty credits separate

A ₹7 assessment followed by a ₹10 collection leaves a ₹3 member credit. If ₹500 of deposit interest is payable, keep ₹500 payable and ₹3 separately identifiable. Paying ₹497 would reduce the member’s interest and obscure the excess collection. Trace any missing assessment before authorising a refund or adjustment.

### R7 — Collect an existing penalty after the rule changes

Suppose ₹210 of valid penalties remained due at the end of September and the scheme discontinued new penalties in October. Carry ₹210 as collection-only, accrue ₹0 further penalty and apply a ₹100 receipt once. The remaining due is ₹110. The effective date in this example is illustrative. Verify the actual October 2026 assessments in §5 against the approved historical rules.

### R8 — Dividend declaration and savings migration

A declared 10% dividend on ₹50,000 of eligible share capital produces ₹5,000 under the dividend process. An interest field in `Mem_Trn` does not trigger daily dividend accrual.

If ₹10,000 of savings moved from `Deposit_Trn` to `Mem_Trn`, link the transfer and establish the effective date. Calculate interest on the single ₹10,000 balance using the applicable source for each period. Counting both would double the interest base to ₹20,000.

### R9 — A matured RD with only three instalments

RD `14290000615` received three ₹500 instalments out of twelve. Expected principal was ₹6,000 and actual principal was ₹1,500. If a verified historical circular established a three-month rate of 4%, the illustrative calculation before penalties would be `₹500 × 3 × 4 × 4 ÷ 2,400 = ₹10`. Settlement would be ₹1,510. Using the full-term 6% would produce ₹15 interest.

**The 4% rate is hypothetical.** Keep this account blocked until the applicable rate or prior settlement is established. Do not extend ordinary accrual beyond maturity without an approved rule.

### R10 — Prevent a second charge for the same period

Suppose the legacy demand due 1 December already includes ₹3,000 earned through 30 November. Starting fresh accrual on 13 November at ₹100 per day would duplicate 18 days, adding ₹1,800 and producing ₹4,800 instead of ₹3,000. Verify coverage for each head, complete the legacy cycle and stop the competing writer before transition.

| Branch | Existing demand due | Illustrative first uncovered day | Illustrative first automatic demand due |
| --- | --- | --- | --- |
| 11005 | 1 Nov 2026 | 1 Nov 2026 | 1 Dec 2026 |
| 1429 | 1 Dec 2026 | 1 Dec 2026 | 1 Jan 2027 |

These illustrations assume full coverage through the preceding month. The actual opening date must follow verified coverage, recoveries and the branch calendar. Neither branch has an approved activation date.

### R11 — Carry forward unpaid interest once

A loan has ₹12,000 calculated and ₹9,000 settled before cutover. On the next day it earns ₹100 with no new release, overdue transition, correction or collection.

| Measure | Reviewed opening | After Day End |
| --- | ---: | ---: |
| Earned unpaid | ₹3,000 | ₹3,100 |
| Unreleased | ₹1,000 | ₹1,100 |
| Due | ₹2,000 | ₹2,000 |
| Overdue portion of due | ₹500 | ₹500 |

Record just ₹100 of new earnings. The ₹500 overdue is already included in ₹2,000 due. Preserve the original periods and cumulative rounding anchor.

For a ₹1,00,000 thrift deposit at 9.5% on a 365-day daily closing basis, one full day earns approximately ₹26.03 before contractual cumulative rounding. A qualifying minimum monthly balance rule may exclude a mid-month receipt. Verify the scheme’s actual rule before choosing the calculation.

## 10. Suggested implementation sequence

| Stage | Work |
| --- | --- |
| 9a.1 | Correct readiness diagnostics, historical demand comparisons and product classification. |
| 9a.2 | Implement settlement evidence matching, precision safeguards and reconciliation records. |
| 9a.3 | Resolve accounting cases, prepare reviewed openings and support collection-only balances. |
| 9a.4 | Repeat readiness checks and all four shadow rehearsals independently for each branch. |

Implementation, financial actions and branch activation remain separate from the approval recorded here.

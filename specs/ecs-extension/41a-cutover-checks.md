# Phase 9 · Read-only cutover rehearsal

Run `dotnet run --file specs/ecs-extension/41a-cutover-checks.cs` for the fixture checks.
Append `-- --ecs-test` for branches 11005 and 1429 using local PGUSER, PGPASSWORD and PGPORT.
Append `--detail` after `--ecs-test` for one JSON object per branch alongside the console summary.
Protect this output as member financial data. Keep it outside version control.

The harness connects to localhost and checks the database name and read-only mode. The repository requires a clean repeatable-read or serializable read-only transaction and rejects enabled branches. The runner rolls back. It performs no registration, import, activation, sequence allocation, staging, calendar update or voucher posting. A successful test exit means the checks ran and the expected pre-activation guards held. Inspect each report's Ready flag, Blockers, Openings, Planned, PenaltyBalances and Windows separately.

## Opening reconciliation

- Use the open branch date. If none exists, the next scheduled working date after the last completed day is a diagnostic candidate only. Do not open a day to make the rehearsal pass.
- Include all verified loan activity before the candidate, with independent ordinary and applicable penal heads. For term deposits use the verified contract and transaction rows. For member deposits key the active ledger by member and scheme. Keep assessed deposit penalties separate. Compare independent ledger aggregates and flag residuals outside the inventory, overpayments and fractional paise. A precision exception in historical salary demand does not authorise changing a loan ledger.
- Match the full branch, product, member, account and head identity. A missing checkpoint means due and first uncovered are unknown. Report unapplied credits separately. Confirm the opening before the first writer runs. Earlier checkpoints with intervening financial activity need reconciliation. Match opening events to unpaid and due, require real release dates, and retain the original transactions.
- The diagnostic reader expects coverage inputs to include `sourceIds` for the verified nonzero calculation and payment rows and a `boundary` object with `date`, `meaning` and a nonempty source-document `reference`. An inclusive stamp advances one day. An exclusive stamp does not advance. A contractual date needs a separately confirmed `exclusive` date. Never choose the latest date as a default. Preserve product-specific inputs including rate history, loan numerator, grace days and deposit rule. The checker does not create those inputs.
- Review the evidence keys in the companion SQL. This reader expects nonempty review references plus explicit boolean future_dated_demand permission. For member ledgers confirmed to be outside interest processing, record the classification evidence under non_interest_ledgers keyed by ledger ID. An actual additional interest-bearing product requires its own calculator and mapping before rollout.

## Reading the shadow results

Planned contains only candidate-day amounts for reconciled streams. No rows means no reviewed calculation was available. The planner uses the Day End loan plan and deposit calculators in memory. On a candidate month-end with valid openings and a resolved demand period, the demand calculation uses preliminary sundry entries and keeps estimates separate. A blocked branch cannot infer a successful zero-demand close.

Historical windows use completed calendar days and explicit holidays. The loan comparison uses an isolated interval with a zero rounding carry for both formulas. It does not supply a production anchor. Principal-based penal calculations use a separate daily sum. Penalties requiring missing overdue allocations are flagged. Term deposits compare a split period against cumulative entitlement. Member deposits require a historical rate rule and anchor. Totals are partial whenever any account is unresolved. SalaryControl is a check of the issued demand components, not a newly posted salary list. Archived balances are checked against verified ledgers.

Historical checks use the available master data. They cannot reconstruct missing historical contract versions, approval evidence or unrecorded due allocations. Rehearse the actual ordinary, month-end, March and April sequence on a reviewed restore before approval. Confirm mapping completeness, old-writer shutdown, backup and restore, running balances, report comparisons, close duration, lock contention and rollback tests independently. Elapsed milliseconds here measure read-only checks only.

## Phase 9a.1 controls

The diagnostic date remains provisional until the branch has one open business day. Run against a read-only snapshot. The branch assertions in the harness describe the investigated pre-cutover dataset and should be reviewed if that dataset changes.

- Inspect `Inventory` by product, member, account and head within the branch. Reasons can overlap. Sum each signed balance once. For example, the four 11005 penal exceptions have both a missing rule and an outside-inventory flag. Their balances are +₹1, −₹1, +₹210 and +₹3. Retain the credit separately.
- Compare `RequiredStreams` with the exact persisted and planned identities. Duplicate, missing and unexpected streams block readiness. `ApprovedExclusions`, `CollectionOnly` and `Unresolved` must be read separately. See Phases 9a.2 and 9a.3 for historical settlement evidence and collection-only servicing. Neither treatment authorises an automatic exclusion.
- Inspect `Target` for existing masters, due dates, effective ledger dates, saved and pending office IDs, verified voucher dates and missing links. A posted legacy period stays blocked even if its effective entries are future-dated. Resolve it through the existing recovery process.
- Read each window's `Historical` result before using `SalaryControl`. Original gross less stopped exclusions gives salary. Restricted and revised amounts, advance and excess collections, and actual receipts remain separate from any new projection. Recovery totals must agree with verified balanced vouchers. Issues suppress the salary control. A successful comparison alone cannot certify Day End.

### Product evidence

The optional `product_rules` array belongs to the existing branch cutover evidence. Each object uses `Branch`, `Product`, `Scheme`, `Head`, `Direction`, `Treatment`, inclusive ISO dates `From` and `Through`, `SourceRule`, `Evidence` and numeric `Reviewer`. Account exceptions also need `Member`, `Account` and `Reason`. Use a single applicable rule for the entire interval. A future approval cannot exempt earlier activity. Overlap, expiry during coverage and conflicting activity require review.

For loans (`LOAN`) assess ordinary and penal receivables independently. For member deposits (`D`) assess the ordinary payable independently of penalties. A reviewed `non-interest` rule still requires principal mapping and cannot hide rates, interest activity or existing coverage. An `accruing` head retains its coverage requirements during a zero-rate period. Member ledger (`MEM`) dividend evidence applies only to transaction type 3 with `separate-product` and source rule `dividend`. Other activity needs its own review. The checker reads disabled registration evidence for rehearsal. Live processing reads enabled, effective registrations only.

### Historical comparison examples

| Demand | Gross | Stopped | Salary | Recovery-only advances |
| --- | ---: | ---: | ---: | ---: |
| 110050000148 | ₹14,009,106 | ₹53,859 | ₹13,955,247 | 1 row, ₹6,889 |
| 14290000093 | ₹5,317,224 | ₹18,698 | ₹5,298,526 | 14 rows, ₹96,543 |

The second demand also contains two stopped zero loan lines. Four of its advance rows have no collection and link to verified vouchers with positive receipts from other lines. Review their IDs in `UncollectedAdvances`. An unexplained zero demand still fails.

Some legacy deposit subtotals repeat the penalty. For detail 110050490322, ₹10,710 + ₹100 + ₹5,717 + ₹107 agrees with the issued ₹16,634. The stored subtotal of ₹22,458 repeats ₹5,824 of penalties. The checker lists these IDs under `LegacyDepositSubtotals` only when the components reconcile to the issued amount and the difference equals the repeated penalty. Other differences block comparison. No saved values are rewritten. New demand validation remains strict.


## Phase 9a.2 historical reconciliation

Use `--ecs-test --repeat` to compare two complete reconciliation results inside the same read-only snapshot. The optional `--detail` output contains account identifiers, evidence and histories. Keep it with authorised reviewers outside version control.

### How to read the result

- `Reconciliation.Allocations` records each contributing source, including balanced siblings. `Matched` means the verified voucher, date, year, direction, ledger and amount controls agree. A single shared debit must cover the full set of source amounts. Multiple debits must match the individual amounts exactly. Repeated equal amounts require explicit leg identification. A missing sibling, partial match, wrong direction or reused leg blocks recognition.
- Check the closure history and entitlement separately. Deleted rows, later activity, a reopened account, outstanding principal and uncertain reversals require investigation. The checker conservatively flags a history containing deleted transactions even if all current legs match.
- For each ordinary interest head, raw unpaid equals calculated less settled. Only an accepted closure can supply the opposite signed difference. The resulting opening must be zero and agree with the independent ledger before exclusion. No entry is posted. Totals separate loan receivables from each deposit product. Do not add a shared voucher total once per source.
- `Pins` compares both sides of the SQL demand review to its frozen inventory. A warning that disappears after a value changes to exact paise still fails. A valid inventory requires a separate `legacy_precision_review` reference.
- `Fields` retains round-trip text, a proposed paise amount, signed change and review state per source. Only eligible legacy ledger values within ₹0.000000001 of the documented amount can enter the opening preview. `Balances` traces both sides of affected loan and thrift accounts, including exact amounts. Approved values stay in the preview until the subsequent balances can also be reconciled. This check grants no tolerance to totals, daily calculations or new postings.

### Evidence format

The existing branch evidence object can contain a `reconciliation` array. Keep earlier decisions in chronological order. Each item uses the exact `Branch`, `AsOf`, `Key`, `Version` (currently `41a-9a.2-v1`) and `Fingerprint` from the review, plus the following fields.

| Field | Meaning |
| --- | --- |
| `Amount` | Documented positive settlement share or independently confirmed paise value of one ledger source |
| `LegId` | Verified voucher transaction ID when multiple legs have the same amount |
| `Decision` | `proposed`, `accepted` or `rejected` |
| `Evidence`, `Entitlement` | References to the reviewed source and contractual entitlement or authorised paise amount |
| `PreparedBy`, `ReviewedBy` | Distinct positive user identifiers |
| `PreparedAt`, `ReviewedAt` | Ordered timestamps with UTC offsets |

Use the latest decision for each key. Missing support remains unresolved or proposed. Changed facts invalidate the decision. This reader neither creates approvals nor verifies the contents of external documents. A reviewer must check those documents. No database schema or registration change is needed to run the checks.


## Phase 9a.3 accounting review and opening preparation

The checker produces detached opening drafts and accounting cases in the read-only snapshot. No result authorises a refund, journal, account closure, opening import or branch activation. Keep detailed output in the authorised review environment.

### Signed exceptions

`Accounting.Cases` separates principal, ordinary interest and penalties by product, member and account. Each case retains its signed balance, verified transactions, ledger, voucher references, owner and proposed action. An accounting case can describe the same money as a readiness issue or precision flag. Never sum these lists together.

- Investigate negative balances individually. Check the original salary receipt, settlement, refunds and transfers. The 11005 principal-only credit of ₹900 is additional to ₹15,500 principal on the two loans with overlapping interest credits.
- Verify entitlement before deciding whether a deposit difference is an excess payment. Keep deposit penalty credits separate. For inactive savings, establish the transfer or reconstruct the contract. Missing rates, unsupported product changes and unsettled precision cases remain blocking.
- Rehearse previously posted corrections using the optional branch evidence array `accounting_resolutions`. Each `AccountingResolution` needs `Branch`, `AsOf`, `Key`, the original case `Fingerprint`, signed `Prior`, `CorrectionId`, `Voucher`, `LegId`, `Action` (refund, transfer or correction), `OriginalReference`, `CorrectionReference`, distinct `Preparer` and `Reviewer` identifiers and ordered `Prepared` and `Reviewed` timestamps. The checker replays the original rows and checks a single exact offset against its verified, balanced voucher, financial year, mapped ledger and direction. Partial, shared, missing or ambiguous corrections require separate review. The decision itself never changes a ledger balance.

### Opening preparation

1. Use `Preparation` to check each candidate's key, source IDs, calculation, settlement, raw unpaid amount and fingerprint. An unsigned draft has no coverage or events. Verify the actual business date and financial year before review.
2. Supply independent evidence in `opening_reviews` using the `OpeningApproval` record. Include the exact `Branch`, `AsOf`, `Key`, `Fingerprint`, `Unpaid`, `Due`, `Anchor`, unrounded `Exact`, posted `Target`, product-specific `Inputs`, `Portions`, `Reference`, `Preparer`, `Prepared`, `Reviewer` and `Reviewed`. Include the reviewed boundary and product inputs described above. Each unpaid portion carries `Start`, exclusive `End`, `Due`, applicable `Overdue`, `Amount` and a unique original `Reference`.
3. The preparation date is the first uncovered day. The checker validates the source boundary and ties each split to the signed unpaid amount. Overdue is included in due. Unreleased is unpaid less due. Negative, stale, overlapping or unsupported values cannot produce a reviewed opening.
4. Prepared events use temporary identifiers. The independently imported stream and events must agree with the draft and the separate ledger controls. A successful preview alone cannot make a branch ready.

### Existing penalties after a scheme change

Use an account-specific `LOAN` / `penal` / `receivable` product rule with treatment `collection-only` and the original rule evidence. The current scheme must have stopped penalties. Verify the mapped principal and penalty ledgers and check scheduled rate changes. The positive reviewed opening must be fully due, with zero new accrual carry and the original release and overdue dates. The opening reviewer must agree with the rule reviewer.

The stream counts once in the required inventory. Its historical opening stays fixed. Day End and demand projections create no further penalty earnings or estimates. Receipts consume eligible unpaid periods in due-date order. A ₹100 settlement against ₹210 leaves ₹110, a retry cannot consume it twice, and a verified reversal restores the original balance. Signed credits require a separate resolution. The existing committed voucher and reprint flow remains in use.


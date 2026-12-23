# 38 — Share Capital Recovery on ECS Loan Sanction and Disbursement

> **Status:** Setup and sanction/disbursement integration implemented — 10 December 2026.
> The owner requested integration after the setup phase. See §§13–15 for the implemented
> rule, departures, verification and rollout requirements. Authenticated browser verification
> remains with the owner; no test banking postings were retained. Rule version 2 (§15)
> excludes principal recovered from the current disbursement proceeds from the capital base.
>
> Builds on [06 — ECS Loan Sanction](./06-ecs-loan-sanction.md),
> [09 — ECS Loan Sanction List](./09-ecs-loan-sanction-list.md) and
> [10 — ECS Loan Disbursement](./10-ecs-loan-disbursement.md), including spec 10 §13.3.
> Once approved and implemented, this specification replaces spec 06 §3.1's new-loan-only
> share-capital formula for ECS. Other sanction and disbursement rules continue to apply.

## 1. Business requirement

Employee societies collect additional share capital from loan proceeds when the member's
existing share capital is insufficient. Only designated ECS loan purposes participate in
the calculation; some purposes are exempt.

Provide a separate setup page to select the participating loan schemes for each society.
At sanction, total the member's principal outstanding under those schemes and the current
loan amount, apply the society's share-capital percentage, round the requirement to ₹10,
and deduct only the shortfall against share capital already held. Where the current scheme
requires surety share-capital matching, calculate and deduct the surety's shortfall too.
Sanction records the deductions; disbursement posts them to the books.

Terminology in the request is interpreted as follows:

- “EPS” refers to the existing **ECS** loan sanction/disbursement flows.
- “barcode” means the authenticated login's **`BrCode`**, stored as `brcode`.
- “scheme_delete = file” means **`scheme_delete = false`**.
- The mapped percentage property is `Map_General.ShareCapitalPercentageOnLoanOS`; its
  database column is **`map_general.sharecapitalpercentageonloanos`**. The spelling
  `sharecapitalpercntageonloanos` in the request is treated as a typing error.

These interpretations and the business choices in §12 remain subject to owner review.

## 2. Loan purposes and TVS example

The setup page lists all schemes satisfying:

```text
loan_schemes.loan_type = 1
loan_schemes.brcode = authenticated BrCode
loan_schemes.scheme_delete = false
```

Select by **`Scheme_Id`**, never by scheme name, ledger or a hard-coded TVS scheme id.
Several schemes can share a ledger and still have different selection settings.

| TVS loan purpose | Include for share capital |
|---|---|
| SURETY LOAN | Yes |
| EDU LOAN | Yes |
| EM LOAN | No |
| EM LOAN2 | No |
| FESTIVAL LOAN | Yes |
| FLOOD LOAN | Yes |

The request repeats “EM LOAN” in the exemption sentence. This draft assumes the two
exempt purposes are **EM LOAN and EM LOAN2**, for confirmation. TVS's percentage is **10%**
as supplied by the owner; implementation must read the branch mapping rather than
hard-code 10. No live database values were checked for this draft.

## 3. Current implementation and required change

| Area | Current code | Proposed behaviour |
|---|---|---|
| Target | `EcsLoanSanctionHandler.GetRecoverablesAsync` uses the new loan amount × mapped percentage | Use selected existing principal outstanding plus the qualifying new loan amount |
| Rounding | Target rounded to whole rupees | Target rounded to a multiple of ₹10; proposed direction in §6.2 |
| Purpose selection | No separate share-capital selection master | New branch-specific setup page and table |
| Member/surety matching | `MatchShareCapital`: 1 = both, 2 = member only, 3 = none | Preserve these meanings alongside the new selection rule |
| Deductions | Separate `MS` and `SS` rows | Retain those statuses and enforce the calculated shortfalls |
| Disbursement | Posts saved share-capital rows; does not recompute their target | Recheck share-capital inputs and shortfalls before posting |

The current loan-balance query in `EcsLoanSanctionRepository.GetLoanBalancesAsync` uses
disbursements less principal collections with valid/date/branch filters. Reuse that
principal basis, checking the code at implementation time. Some older specifications,
comments and closure logic describe a `San_Amt` basis; **sanctioned amount is not the
principal-outstanding source for this feature**.

The current sanction validator caps submitted `MS`/`SS` amounts but does not require
the complete calculated shortfall or prevent omission of a required row. This feature
needs server enforcement, as described in §7.

## 4. New setup page

**Title:** ECS Share Capital Loan Selection

**Proposed route:** `/ecs-sharecapital-loan-selection`

The page shows the society/branch, mapped percentage and share-capital ledger read-only.
The percentage remains maintained through the existing general mapping; this page
does not introduce a second percentage setting.

| Select | Scheme code/id | Loan purpose | Share-capital matching |
|---|---|---|---|
| Checkbox | Scheme_Id | Scheme_Name | Member and surety / Member only / None |

- Load every active `Loan_Type = 1` scheme for the login branch, selected or otherwise.
- Provide **Select All**, **Clear All**, **Save** and **Reload**. Display the selected count.
- Explain: “Selected loan purposes contribute principal outstanding to share-capital
  calculation. Excluded purposes do not trigger share-capital recovery under this rule.”
- Proposed permissions: **Admin** saves; Admin, Maker and Checker can view. Enforce both
  role and ECS society type on the server as well as the page. Confirm these roles in §12.
- Save the complete branch selection atomically. Reject unknown, duplicate, deleted,
  other-branch or non-type-1 scheme ids. Reject a stale save if another user changed
  the selection after the page was loaded.
- Saving no selected schemes is allowed as an explicit setup decision, with a clear
  confirmation. Show “No loan purposes selected; no share-capital recovery under this rule.”
- A newly created scheme starts unselected and is visible on the next load. Do not
  automatically select it based on its name or `MatchShareCapital`.
- Add a branch-appropriate ECS menu entry whose form name resolves to the route, following
  the existing DB-driven menu conventions. Direct URLs require the same authorisation.

## 5. Proposed selection table and calculation record

### 5.1 `ecs_sharecapital_loan_schemes`

One maintained row per branch and scheme. Store both selected and unselected states so
an intentionally empty selection can be distinguished from a branch not yet configured.

| Proposed model property / database column | Type | Purpose |
|---|---|---|
| `SCSelection_Id` / `scselection_id` | numeric, application-assigned primary key | Follow the repository's MAX+1 allocation convention |
| `BrCode` / `brcode` | Same string type/length as the existing branch key | Society/branch ownership |
| `Scheme_Id` / `scheme_id` | bigint | Existing `Loan_Schemes.Scheme_Id` |
| `IsSelected` / `isselected` | boolean, default false | Whether this purpose participates |
| `SCSelection_Delete` / `scselection_delete` | boolean, default false | Module-specific soft delete |
| `Usr_Id` / `usr_id` | numeric | Last saving user |
| `Yr_Id` / `yr_id` | numeric | Financial year of the save; not a filter on continuing setup |
| `Selection_Date` / `selection_date` | timestamp without time zone | Branch business date of the save |

Enforce uniqueness on `(brcode, scheme_id)` and reuse an existing row when changing
its state. Every query and join must explicitly filter the authenticated branch.
Selections continue across financial years; changing `Yr_Id` must not reset them.

On Save, persist a row for every current active type-1 scheme, including unchecked
schemes. No live configuration rows means **setup incomplete**, not “select all”.
An all-false saved set means **intentionally select none**. A missing table means the
database setup is unavailable and must produce a clear error, never a zero deduction.

Retain rows for removed schemes for traceability. If a selected scheme is deleted or
changes category, require the Admin to review and save setup again; do not silently
drop its outstanding from a previously reviewed calculation.

### 5.2 Sanction calculation record

Propose one additive, nullable text field on `loan_sanction`, for example
`ShareCapitalCalculationData` / `sharecapitalcalculationdata`, containing a versioned
JSON calculation record. Confirm the storage choice during implementation review.
Keep monetary deductions in the existing sanction transaction rows.

The record should capture the rule version, business date, selected scheme ids,
percentage, share-capital ledger, current scheme selection and matching mode,
included loan ids and principal balances, current loan amount, target before/after
rounding, member/surety ids, their held share capital, and the two shortfalls.
Include a fingerprint of the relevant setup and source inputs for stale-data checks.
For no matching, record why the rule did not generate deductions.

The saved calculation must remain reproducible after setup changes. Old null records
must remain readable. An awaiting-disbursement sanction without the new calculation
record, or carrying the earlier version-1 calculation, must be refreshed and saved under
the current rule before disbursement;
already disbursed loans and posted vouchers must not be recalculated retrospectively.

DDL and menu SQL belong in **`38-sharecapital-on-ecs-loans.sql`**, applied externally
and additively. The setup phase is now included in that file and applied as recorded
in §13. The nullable calculation-record column was added in §14; the version-2 rule
in §15 needs no further schema change.

## 6. Calculation rules

### 6.1 Existing principal outstanding

For each loan of the member under a selected scheme, as on branch business day `D`:

```text
PrincipalOS(loan, D) = max(0, sum(Disb_Amt) - sum(PrlColl_Amt))
SelectedPrincipalOS = sum(PrincipalOS for qualifying loans)
```

- Use posted, valid (`Voc_Status = 'V'`), non-deleted loan masters and transactions,
  with `BrCode` on every source. Transactions include the whole business day:
  `Trn_Date < D + 1 day`. Exclude future-dated and pending/unapproved transactions.
- Select loans by the member's id and scheme membership in the new selection table.
  Count each loan once, even if joins could otherwise duplicate rows.
- Use open loans for the current-day sanction calculation. Closed loans with no
  principal contribute zero. A closed loan carrying positive posted principal needs
  investigation and must not silently disappear from the required capital calculation.
- Include principal outstanding on selected loans whether overdue, not yet due,
  deductable or non-deductable. The new selection is independent of
  `DeductPreviousLoans`, `AdoptLoanLimit` and existing recovery-grid classifications.
- Exclude interest, penal interest, charges, demands, deposits, RD/FD loan categories,
  and undisbursed sanctions. Do not use the original sanctioned amount or instalment
  amount in place of principal outstanding.
- Clamp each loan's negative net principal to zero before summing. Do not offset one
  loan's outstanding with an overcollection on another loan.

**Owner clarification, rule version 2 (§15):** subtract principal actually recovered from
these disbursement proceeds from each selected loan's posted outstanding before adding
the gross new loan. A fully recovered old loan contributes zero; a partially recovered
loan contributes only its unrepaid principal. A loan under the same purpose is not
excluded merely because its purpose matches: its actual principal recovery determines
the reduction. Interest, penal interest and other recoveries do not reduce principal.

### 6.2 Member requirement and ₹10 rounding

For a **selected current scheme** that requires matching:

```text
RemainingOS(loan) = PrincipalOS(loan, D) - ValidatedPrincipalRecoveryFromProceeds(loan)
MemberBase       = sum(RemainingOS for selected loans) + CurrentGrossLoanAmount
RawRequirement   = MemberBase * ShareCapitalPercentageOnLoanOS / 100
RequiredCapital  = RoundTo10(RawRequirement)
HeldCapital      = sum(valid share-capital receipts - payments through D)
MemberShortfall  = max(0, RequiredCapital - HeldCapital(member, D))
```

Read held capital from `mem_trn` for the subject member, authenticated branch and
`map_general.sharecapital_led_id`, using valid, non-deleted entries through the whole
business day. Do not include pending receipts, another member's shares or unrelated ledgers.
Use the mapped ledger balance without silently converting a negative held balance to zero;
flag such a balance for review before saving.

**Proposed rounding, requiring confirmation:** nearest multiple of ₹10, with an exact
₹5 midpoint rounded upwards (`AwayFromZero` for these non-negative requirements):

```text
RoundTo10(x) = 10 * Round(x / 10, 0, AwayFromZero)
₹42,034 → ₹42,030; ₹42,035 → ₹42,040; ₹42,036 → ₹42,040
```

Apply the percentage to the aggregate once and round once. Do not round each loan's
contribution separately or first round to whole rupees. Preserve paise in held capital
and the final difference; round monetary storage/comparisons to paise. For example,
a ₹42,040 target less ₹25,005 held means ₹17,035 additional capital, not ₹17,040.
If the society instead requires rounding **up to the next ₹10** or collecting whole
₹10 units, the approved rule and examples must be changed before implementation.

### 6.3 Excluded current scheme and matching mode

Proposed interpretation: an **unselected current scheme triggers neither `MS` nor `SS`**,
even if the member has existing selected loans with a share-capital shortfall. Its
principal is also excluded when calculating capital for another selected loan.

For a selected current scheme, apply its `MatchShareCapital`:

| Value | Member deduction | Surety deduction |
|---|---|---|
| 1 — Member and surety | Member shortfall | Surety shortfall |
| 2 — Member only | Member shortfall | None |
| 3 — None | None | None |

Selection governs inclusion in the outstanding base; matching mode governs recovery
on the current sanction. Thus a selected existing loan can contribute principal even
if that existing scheme's matching mode is 3. An unsupported current matching value
must be reported for correction rather than silently interpreted as “none”.

### 6.4 Surety requirement — proposed interpretation for review

Preserve the existing ECS meaning of **matching**: where the current scheme's
`MatchShareCapital = 1`, compare the surety's own held capital against the **same
RequiredCapital calculated for the borrowing member in §6.2**:

```text
SuretyShortfall = max(0, RequiredCapital - HeldCapital(surety, D))
```

Evaluate the two shortfalls independently. Excess shares held by one person do not
reduce the other person's shortfall or increase the target. Credit an `SS` deduction
to the surety's own member account, not to the borrower.

“Similar math” could alternatively mean using the surety's own selected-loan principal
outstanding plus the current guaranteed loan amount as a separate base. The request
does not settle this distinction. **The same-target interpretation above is a proposal,
not an approved decision**; §12 explicitly asks the owner to choose. Do not sum other
guarantees or introduce a cumulative guarantee-exposure rule without that decision.

If matching mode 1 applies, require a valid, different surety member in the same branch.
Preserve the existing registered-surety and surety-overdue validations independently.

## 7. Sanction behaviour and validation

On scheme selection, Get Recoverables, amount/surety changes and sanction modification,
calculate the new target and shortfalls using current setup and the branch business date.
Recalculate MS/SS when a principal recovery is edited, removed or added from the
non-deductable grid. Preserve the other chosen recoveries while refreshing share rows.
Show a read-only calculation panel with:

- Included existing loans: loan number, purpose and principal outstanding, plus total.
- Current gross loan amount, qualifying base, mapped percentage and rounding rule.
- Total required capital, held capital and additional capital, separately for member
  and surety; explain when an excluded scheme or matching mode disables a deduction.

Rename the ambiguous current **Required Share Capital** display so the user can
distinguish **Total Required Share Capital** from **Additional Share Capital to Recover**.
The Office Note, saved sanction view and reprint should show the saved calculation.

When positive and applicable, generate exactly one mandatory `MS` row and one mandatory
`SS` row. They are calculated deductions: users cannot remove, reduce, duplicate or
override them through the grid or a manual share-ledger line. Reject API attempts to
omit a required row, change its member/ledger or bypass the matching rule. Existing
unrelated manual deductions continue through their current validation.

```text
TotalReceiptAmount = all other recoverables + MemberShortfall + SuretyShortfall
NetDisbursable     = CurrentGrossLoanAmount - TotalReceiptAmount
```

Only applicable shortfalls enter that total. If held capital meets/exceeds the target,
generate no deduction for that person and no automatic refund. Preserve the existing
positive-net-disbursement and eligibility checks with the revised deductions.

Save must recompute on the server using authenticated branch/user/year and the open
business day. If relevant setup, loans, shares or resulting deductions changed since
preview, require refreshed recoverables and review. Do not accept client-calculated
balances or silently change the net payment. Missing/ambiguous branch mapping, missing
ledger, incomplete setup or invalid percentage must produce a clear error. Proposed
percentage range is `0..100`; an explicitly configured 0 means zero requirement,
whereas missing configuration must not be treated as 0.

Save the sanction, calculation record, eligibility and deduction lines atomically.
Sanction remains a reservation and creates no share receipt or financial voucher.
Preserve modify's existing behaviour: cancel the old sanction and issue a new id.

## 8. Disbursement and posting

Section 19 supersedes the share-capital rechecks and batch restrictions in this section.

In both **Disbursement Preview** and the final posting transaction:

1. Reload the saved calculation, applicable setup, selected loan principal and held
   capital through the current open business day. Recalculate using the same rule
   used at sanction, including applicable `MatchShareCapital` and subject identities.
2. Compare relevant inputs and expected `MS`/`SS` with the saved sanction. On a material
   change, block with “Share-capital calculation has changed. Modify the sanction,
   review recoverables and save again before disbursement.” Do not revise the bank
   payment automatically. Retain the existing checks for stale interest and later transactions.
3. Prevent duplicate credit where a batch shares a borrower or a surety. Proposed
   initial rule: refuse a batch if a member appears as borrower or matching surety in
   more than one selected sanction; ask the operator to disburse separately and refresh
   the next sanction. Unrelated members' sanctions can still be posted together.
4. Protect the final reads and posting against concurrent share/loan postings and setup
   changes. A transaction alone at default isolation is insufficient. Choose compatible
   database locking or serializable validation with a retry message during implementation;
   failure must roll back the whole run, including voucher numbers and sanction status.

Retain the existing disbursement accounting pattern:

| Deduction | Member subledger | Financial voucher |
|---|---|---|
| `MS` | `mem_trn`, `trn_type = 3`, borrower `mem_id`, mapped share ledger, receipt = shortfall | Credit share capital, status `MS`, borrower identity |
| `SS` | `mem_trn`, `trn_type = 3`, surety `mem_id`, mapped share ledger, receipt = shortfall | Credit share capital, status `SS`, surety identity |

The new loan is debited for the gross disbursement, deductions are credited to their
respective ledgers and the bank is credited for the net amount. All entries use the
committed voucher id, branch business date and authenticated year/branch. New loan,
recoveries, share receipts, voucher/bank rows and sanction completion commit together.
Reuse the existing in-memory id allocator for multiple rows in one posting.

After commit, retain the automatic issued receipt/payment voucher display and reprint
path (`api/loansanction/DisbursementVoucher/{vocId}`). Print customer/member and office
audit copies from committed numbers, active lines, member identities, bank references
and paise totals. The member and surety credits must remain separately identifiable.
Failed/staged postings issue nothing; cancelling print or reopening a saved voucher
must never create another financial posting.

## 9. Worked example — TVS at 10%

This example assumes no principal is recovered from the new proceeds. It uses
nearest-₹10 rounding and same-target surety matching.
The current loan is selected and has `MatchShareCapital = 1`.

| Borrower's existing loan | Principal outstanding | Included |
|---|---:|---|
| SURETY LOAN | ₹2,05,000 | Yes |
| EDU LOAN | ₹65,000 | Yes |
| EM LOAN | ₹50,000 | No |
| EM LOAN2 | ₹20,000 | No |
| FESTIVAL LOAN / FLOOD LOAN | ₹0 | Yes |

| Calculation | Amount |
|---|---:|
| Selected existing principal | ₹2,70,000 |
| Current gross loan | ₹1,50,350 |
| Qualifying base | ₹4,20,350 |
| 10% before rounding | ₹42,035 |
| Total required capital after rounding | ₹42,040 |
| Borrower's held share capital | ₹25,000 |
| **MS deduction** | **₹17,040** |
| Surety's held share capital | ₹35,000 |
| **SS deduction** | **₹7,040** |
| Total share deductions | ₹24,080 |
| Net disbursement before any other recoveries | ₹1,26,270 |

Interest and penal balances on these loans do not affect the ₹4,20,350 share-capital
base. Other loan recoveries and charges still reduce the actual net disbursement.
If the current loan were EM LOAN or EM LOAN2, the proposed exclusion rule would
generate neither `MS` nor `SS` from this feature.

## 10. Implementation boundaries after approval

Follow the existing client → live-host controller → handler → unit of work/repository
architecture. The live host is `Infin8.Coapp.UI`, not the old parallel API project.

| Area | Expected work |
|---|---|
| Models/repository | Selection entity and context mapping; branch-scoped reads/save; calculation-record persistence; unit-of-work wiring |
| Business logic | One shared, deterministic calculation rule used by sanction and disbursement; enforce required rows and stale-input checks |
| DTOs | Selection page contracts and explicit calculation breakdown; retain existing deduction statuses |
| Live host | Authorised ECS setup endpoints, sanction/disbursement integration and DI registration |
| UI.Client | New setup page; calculation panel; mandatory share rows; saved view and Office Note breakdown |
| External SQL | Additive schema, uniqueness/indexes and ECS menu entries in the eventual companion SQL file |

No new loan category, separate percentage source, EF migration, hard-coded scheme
names, PCARDB rule change or retrospective share adjustment is proposed. Do not change
or commit `Infin8.Coapp.UI/appsettings.json`. Before rollout, configure and verify each
ECS branch's percentage, ledger and selected scheme ids; do not copy TVS's selection
to other societies automatically.

## 11. Acceptance scenarios for implementation

These are review/verification requirements, not checks already performed.

| # | Scenario | Expected result |
|---|---|---|
| 1 | Open setup in two ECS branches | Each sees only its own active type-1 schemes and selection |
| 2 | Save TVS example selection and reload | Four purposes checked; EM LOAN and EM LOAN2 unchecked |
| 3 | Submit a non-type-1, deleted or other-branch scheme id | Server refuses; previous selection remains intact |
| 4 | Unconfigured branch versus explicitly saved empty selection | Setup-required error versus intentional zero participation |
| 5 | Add a new scheme, or concurrently edit selection | New scheme starts unchecked; stale save is refused |
| 6 | Multiple loans, partial disbursements and principal collections | Sum actual posted principal by loan; no sanctioned-amount substitution |
| 7 | Interest/penal, future, deleted, pending or other-branch rows | None enters the principal base or held-capital balance |
| 8 | Same-day posted share receipt or principal recovery | Included through the end of the business day |
| 9 | ₹42,034 / ₹42,035 / ₹42,036 raw targets | ₹42,030 / ₹42,040 / ₹42,040 under proposed rounding |
| 10 | Member or surety shares equal/exceed target | No deduction for that person; no automatic refund |
| 11 | Matching modes 1, 2 and 3; unselected current purpose | Both / member only / neither; excluded purpose generates neither |
| 12 | Insufficient surety shares | SS reduces borrower net and credits the surety's account |
| 13 | Remove, reduce, duplicate or forge MS/SS; manual-ledger bypass | Server rejects; full authorised shortfall is enforced |
| 14 | Old loan repaid from the new loan proceeds | Fully recovered principal excluded; partial recovery leaves only unrepaid principal in base (§15) |
| 15 | Shares, principal, percentage, purpose selection or surety changes after sanction | Disbursement blocks and requires reviewed modification |
| 16 | Shared borrower/surety in a batch; concurrent overlapping posts | No duplicate capital collection; refuse/retry under §8 |
| 17 | Deductions leave no positive net; missing mapping or ledger | Clear error; nothing posted |
| 18 | Disbursement fails midway or is submitted again | Atomic rollback or already-disbursed refusal; no duplicate shares/voucher |
| 19 | Successful posting and voucher reprint | Separate MS/SS agree with member ledgers; balanced totals and both copies; no repost |
| 20 | Historical disbursed loan, PCARDB flow, old pending ECS sanction | Historical books unchanged; PCARDB preserved; pending ECS sanction refreshed before posting |

Use `dotnet build Infin8.Coapp.sln` and a suitable PostgreSQL development database for
implementation verification. A build alone cannot verify these banking calculations
or database-dependent flows.

## 12. Decisions requested in this review

| # | Point to approve | Proposal in this draft |
|---|---|---|
| 1 | Exempt TVS purposes | EM LOAN and EM LOAN2 are the repeated exemption in the request |
| 2 | Meaning of “rounding to Rs. 10” | Nearest ₹10, midpoint upwards; confirm if it must always round upwards instead |
| 3 | Surety calculation base | Same required target as borrower, less surety's own shares; confirm whether surety's own selected outstanding plus this loan is intended instead |
| 4 | Existing principal repaid from the same proceeds | Owner clarified: subtract validated principal recovery before calculating capital (§15) |
| 5 | Current loan is an excluded purpose | No MS/SS recovery on that sanction, even if selected older loans have a shortfall |
| 6 | Purpose selection and matching interaction | Selected existing loans contribute regardless of their matching mode; current mode controls who pays |
| 7 | Held shares not in ₹10 units | Round total requirement only; collect the exact remaining difference to paise |
| 8 | Setup authority and explicit empty selection | Admin saves; Maker/Checker view; saved empty selection allowed; incomplete setup blocks matching |
| 9 | Changes between sanction and disbursement | Revalidate and require modification; do not silently alter saved net payment |
| 10 | Overlapping parties in a disbursement batch | Initially require separate, sequential disbursements with refreshed sanctions |

This table preserves the choices identified during review. Following the owner's request
to continue integration, the implementation uses the documented proposals as described in
§14. Any later change to the rounding, base or matching rule needs a new rule version and
reviewed refresh of pending sanctions. Purpose exemptions remain controlled by saved setup.

## 13. Setup-page implementation — 10 December 2026

The owner requested a runnable setup page and table, a menu under Administration / Products,
and support for running the new page from VS Code. That first phase implemented selection
setup; sanction and disbursement integration followed in §14.

- **Page:** `/ecs-sharecapital-loan-selection`, implemented in
  `Infin8.Coapp.UI.Client/Pages/Products/ECSShareCapitalLoanSelection.razor`.
  Shows the authenticated society/branch, existing mapped percentage and ledger, open
  business date, saved revision, every active branch type-1 scheme and matching mode.
  Provides Select All, Clear All, Save Selection and Reload; shows selected count and
  confirms empty selections, a mapped zero percentage, and retirement of removed purposes.
- **API:** `GET` / `POST api/ecssharecapitalsetup`, through the live host, handler and
  unit-of-work/repository. Admin, Maker and Checker can read; only Admin can save.
  Both actions enforce ECS type and use the authenticated branch. Audit user/year/date
  are server supplied. Saving requires the open business day to agree with the session
  and financial year. Mapping/ledger errors allow viewing but disable saving.
- **Storage:** `ecs_sharecapital_loan_schemes` records selected and unchecked states with
  branch/scheme uniqueness. An additional `ecs_sharecapital_setup` header records branch,
  revision and save audit fields, distinguishing a saved empty selection even when no active
  schemes exist. Selections continue across financial years. No selections are preseeded.
- **Stale saves:** the view token covers setup revision, selection rows, catalogue,
  mapped percentage/ledger and business day. Every save rechecks it under a transaction.
  A setup advisory lock protects MAX+1 allocations; short-lived share locks protect the
  source catalogue/mapping/ledger/business-day reads. Conflicts require reload/review.
  These setup locks do not implement the future financial-posting concurrency policy in §8.
- **Removed purposes:** previously selected deleted/reclassified/missing schemes are listed
  explicitly. A reviewed save clears and soft-deletes those selections while retaining the
  rows. Reintroduced schemes start unchecked. Invalid, duplicate or foreign scheme ids
  are rejected without saving any selection changes.
- **Menu:** SQL adds the form to the existing shared Administration → Products catalogue.
  It inherits Administration's Admin role. Maker/Checker can read through the direct URL.
  The menu handler hides only this new form for non-ECS branches, preserving existing
  menu visibility. Page and API permissions are enforced independently.
- **SQL:** the additive, rerunnable companion SQL was applied to the locally configured
  `ECS` database. It creates the two setup tables and menu form only. When switching to
  another database, apply the same SQL there before opening setup. The app reports missing
  setup schema clearly; it does not create schema automatically.
- **VS Code:** select **ECS: Launch HTTP (localhost:5247)** in Run and Debug and press F5.
  It builds the solution, starts `Infin8.Coapp.UI` and opens the home/sign-in flow at
  `http://localhost:5247/`; after signing in, use Administration → Products. A separate
  **run ECS (http 5247)** task starts the HTTP host without debugging. Stop an existing
  host on port 5247 before starting another. The existing HTTPS configuration remains.
  `Infin8.Coapp.UI/appsettings.json` was not changed.

Verification: solution build passes with existing warnings. Database-backed handler checks
covered both ECS branches, six TVS schemes, selected/unchecked row persistence, save/reload,
explicit empty setup, stale edits, duplicate/foreign scheme rejection, row reuse, catalogue
changes and reviewed retirement. All test writes were rolled back; no branch selection or
loan-product change was retained. The updated host starts at `http://localhost:5247`, the
setup route requires authentication, and the login page loads. Authenticated browser layout
and interactive controls await owner verification after sign-in.

## 14. Sanction and disbursement integration — 10 December 2026

The owner requested that the saved selection now participate in sanction and disbursement.
This initial phase adopted the documented draft calculation as rule version 1. Its
pre-repayment base was subsequently replaced by the owner's version-2 rule in §15;
the remaining source, validation and posting protections below continue to apply:

- Only saved selected purposes contribute existing principal. There are no hard-coded
  TVS scheme names, ids or exemptions. A missing setup marker blocks with an Admin setup
  message; an intentionally empty saved selection generates no matching deductions.
- For a selected current purpose in mode 1 or 2: aggregate each qualifying loan's
  `max(0, posted disbursements − posted principal collections)`, add the gross current
  loan, apply the mapped percentage once and round to nearest ₹10, midpoint upwards.
  Existing principal repaid from these proceeds is not subtracted from this base.
- Mode 1 independently compares borrower and registered surety held shares against the
  same target. Mode 2 compares borrower shares only. Mode 3 and excluded current purposes
  generate no MS/SS and show the reason; their applicable requirement/base is displayed as
  zero. Matching mode 1 requires a valid, different, registered open surety even when the
  scheme's separate surety-required flag is off. Its overdue check also applies.
- All source reads enforce the authenticated branch, validity/deletion flags and the whole
  business day (`trn_date < D + 1`). They exclude other loan categories, undisbursed sanctions,
  future, pending, deleted and foreign rows. A closed selected loan with positive principal
  and negative held capital requiring review block saving instead of being silently ignored.
- `EcsLoanShareCapital` owns the shared source/calculation path. `EcsShareCapitalCalculator`
  is DB-free; it uses decimal arithmetic internally for rounding and retains paise in the
  existing double-valued monetary contracts. It validates mandatory MS/SS rows, including
  identity, ledger, exact shortfall, uniqueness and rejection of manual-ledger bypasses.
- Preview returns `ShareCapitalCalculation` and its fingerprint. Save accepts only that
  reviewed fingerprint, recomputes all sources, rejects stale/omitted/tampered deductions,
  and saves the server calculation in nullable `loan_sanction.sharecapitalcalculationdata`.
  Historical null records remain readable. Pending null/invalid records cannot disburse.
- The calculation snapshot supplies the read-only breakdown on Recoverables, saved views
  and the HTML Office Note. It preserves held capital to paise instead of using rounded
  legacy header fields. RDLC Office Note notes also include the saved calculation and
  included loans; existing legacy header fields remain compatible.
- Both disbursement preview and final posting recompute and compare fingerprints and
  expected MS/SS. Changes require a reviewed modification; bank payment is not silently
  adjusted. A business-date change alone does not stale an unchanged principal/share
  calculation. Existing stale recovery-interest and later-transaction checks still apply.
  A setup revision change is conservative: it requires review even if the amount is equal.
- **Modification departure from specs 06/09:** an awaiting-disbursement sanction can be
  replaced after an intervening loan transaction once fresh recoverables are reviewed.
  Keeping the old unconditional modify block would prevent the required recovery path.
  Borrower identity cannot change. The old sanction/lines/eligibility are soft-deleted and
  a new id issued atomically. The UI requires Get Recoverables before modifying. Deletion
  retains its existing later-transaction restriction; posting retains all stale checks.
- Batches refuse any shared borrower or applicable matching surety, even if a shortfall
  happens to be zero. Separate disbursement followed by refresh of the next sanction is
  required. MS credits borrower shares; SS credits surety shares; both reduce borrower net.
- **Concurrency policy:** sanction save/delete and final disbursement acquire short table
  locks before source reads or id allocation. Setup, scheme, mapping, ledger, member and
  business-day sources use SHARE locks; sanction/posting tables use SHARE ROW EXCLUSIVE
  locks. This coordinates with existing writers without requiring advisory-lock changes
  throughout the application, preventing insert phantoms and duplicate allocation. The
  initial policy is deliberately coarse and can briefly delay writes in other branches;
  lock timeout/deadlock/conflict returns a retry message and rolls back the operation.
- **Imported-id correction:** local TVS voucher rows retain legacy ids outside the TVS
  numeric range. ECS disbursement now allocates MAX+1 within the authenticated branch's
  numeric namespace, counting every occupied PK in that namespace, regardless of the
  legacy row's branch tag. This avoids false exhaustion and cross-tagged PK collisions.
  Business-data queries remain branch-filtered; no historical ids are changed.
- The existing automatic post-success voucher preview/reprint path is retained. Printed
  MS and SS labels distinguish borrower and surety. Type-14 cheque references now appear
  on payment copies. Customer/member and office audit copies use saved numbers and paise
  totals; reprint remains read-only.

**Rollout:** apply the companion SQL before running this build on each target database,
including `ecs_test` when switching to it. The updated SQL was applied to the configured
local `ECS` database. Review/save each branch's purpose selection before sanctioning and
refresh pending old sanctions before disbursement. No purpose selection was preseeded and
`Infin8.Coapp.UI/appsettings.json` was not changed.

**Verification:** solution build passes. A rollback-only database integration run passed
46 checks: worked example/rounding/paise, matching modes, posted/date/branch source filters,
mandatory rows and bypass rejection, concurrent share/loan writers, reviewed modification
after an intervening repayment, persisted snapshot/Office Note, disbursement staleness,
legacy pending sanctions, overlapping batches, actual posting rows and balanced voucher
queries, borrower/surety credits, cheque side, read-only reprint and repeat-posting refusal.
All fixture and financial writes were rolled back; count checks confirmed restoration.
Six additional component-render checks passed for customer/audit receipt and payment copies,
saved dates/numbers/paise totals, separate MS/SS labels, payment-side cheque references and
the shared calculation breakdown. Authenticated browser interaction and Windows RDLC PDF
layout remain owner verification.

## 15. Owner correction — principal recovered from the current loan proceeds

The owner clarified the replacement-loan calculation using the actual Surety Loan case.
This decision supersedes version 1's instruction to retain pre-repayment principal.

| Selected existing loan | Posted principal | Recovered from current proceeds | Principal left in base |
|---|---:|---:|---:|
| 11003484 — Surety Loan | ₹6,12,000 | ₹6,12,000 | ₹0 |
| 13000264 — Festival Loan | ₹6,200 | ₹0 | ₹6,200 |
| 12000363 — Education Loan | ₹17,000 | ₹0 | ₹17,000 |
| **Total** | **₹6,35,200** | **₹6,12,000** | **₹23,200** |

```text
Qualifying base = ₹23,200 + current gross loan ₹6,73,800 = ₹6,97,000
Required shares = ₹6,97,000 × 10% = ₹69,700
Member MS       = max(0, ₹69,700 − held ₹69,700) = ₹0
Surety SS       = max(0, ₹69,700 − held ₹63,500) = ₹6,200
```

- Rule version 2 records each selected loan's principal before recovery, the principal
  recovered from these proceeds and the remaining principal, with aggregate before/
  recovered/remaining figures. It does not subtract interest, penal, charges or share
  deductions. No loan number, scheme name or amount in this illustration is hard-coded.
- Default preview uses the scheme's generated principal recoveries. When the operator
  edits or moves recovery rows, the request carries the chosen principal recoveries;
  an explicit empty set means none. Partial recovery reduces the base only by the actual
  amount recovered, never by the whole loan merely because the purpose matches.
- Sanction save derives the recovery set from submitted non-manual P rows, validates
  those rows against server-owned loan balances, then rechecks the calculation against
  the final rows that will post. Omitting a claimed principal repayment cannot lower the
  share-capital requirement. Disbursement uses saved P amounts in the same shared rule.
- The UI refreshes mandatory MS/SS after a principal amount edit, removal or addition,
  preserving chosen loan/other deductions. The breakdown explicitly shows recovered
  principal and marks fully recovered loans as excluded from the base. Saved views and
  Office Notes use the saved version-2 calculation.
- Version-1 JSON remains readable with its original fingerprint/figures for historical
  views and reprints. Pending version-1 sanctions must be reviewed and saved again;
  already posted books are not recalculated. This is a JSON rule change, requiring no
  additional table/column or configuration change.

Verification: build passes. A read-only recoverables preview for the actual loan 11003484
returned a ₹6,97,000 base, ₹69,700 target, no MS row and SS ₹6,200. The expanded integration
run passed 57 checks, including the owner's exact example, partial recovery, over-recovery
rejection, version-1 fingerprint compatibility, default preview, save omission/bypass checks,
and actual replacement posting inside a transaction that was rolled back. No test banking
entries, product edits or setup edits were retained.
Seven component-render checks also passed, including the replacement breakdown's
fully recovered loan explanation, remaining principal and corrected target.


## 16. Owner changes — optional deductions, simpler display and instalment refresh

These decisions supersede the mandatory MS/SS restrictions above for new/reviewed sanctions.

- Recoverables, saved views and all Office Note formats omit the aggregate "Selected
  principal before recovery" and "Less principal recovered from these proceeds" rows.
  Keep per-loan outstanding/recovered/remaining principal (including zero remaining),
  selected principal remaining after recovery, current gross loan, qualifying base,
  requirement before nearest-ten rounding (display two decimals), and total required
  capital. The underlying calculation retains its full precision before rounding.
- Both MS and SS rows have Modify and Delete controls. A user may reduce a recovery
  within zero and its calculated shortfall, or cancel it. There is a restore-calculated
  action. No identity/ledger change or manual share-ledger bypass is permitted.
- Rule version 3 saves explicit MS/SS choices, original calculated shortfalls and final
  recovery amounts in the existing JSON snapshot, alongside the sanction's authenticated
  user/business-date audit. A zero choice suppresses that row; merely omitting a required
  row without an explicit reviewed choice is rejected. Repeated Get Recoverables retains
  choices. Changing the scheme/member/surety clears choices; an out-of-range choice after
  a balance/base change requires review or restoration.
- Save revalidates the choices and fingerprint against actual validated principal rows.
  Disbursement replays the saved choices, so a cancelled deduction is not regenerated.
  Posting/net proceeds and voucher reprints use the selected recovery amounts. Old
  version-1/2 snapshots retain their original fingerprints for history. Pending version-2
  sanctions remain compatible because their principal rule is unchanged; version-1 still
  requires review. No SQL/schema change is required.
- Example: member 04173, surety 04033, gross loan 316000, old principal 165094 fully
  recovered: remaining principal 0; required shares 31600. With surety held shares 22000,
  calculated SS is 9600. Deleting SS records recovery 0 and leaves that 9600 available in
  proceeds, because the surety's own loan will recover his shares separately. The system
  does not predict another pending sanction or automatically cancel this deduction.
- Office Note Print uses the shared HTML breakdown. PDF and Excel download buttons use
  the same saved data through `OfficeNoteExport/{id}?format=pdf|xlsx`, with original and
  selected recovery amounts disclosed for overrides. The existing JSON/base64 OfficeNote
  PDF endpoint is preserved using the cross-platform exporter.
- Amount/period changes recalculate the instalment immediately using one shared Utility
  calculation (including EMI schemes), after any remaining-service cap. Get Recoverables
  computes the initial value but preserves an operator's later increase on subsequent
  clicks. Save continues to enforce the server-calculated minimum. Scheme/member reset
  starts a fresh calculation; saved sanctions retain their chosen instalment on loading.


Verification: the integration harness passed 75 checks, including explicit cancellation of
both MS/SS, independent surety modification, original versus chosen amount persistence,
modified/cancelled posting and voucher reprint, unchanged version-2 pending disbursement,
and rollback restoration. Sixteen component/page/export checks passed, including repeated
fetch preserving a manual instalment increase and immediate amount/period recalculation.
Sample PDF and XLSX exports were rendered and visually checked; long spreadsheet headings
wrap and the pre-rounding requirement displays two decimals. The owner's open browser
still showed its prior form with dotnet-watch ENC0046 (restart required); it was not
refreshed or submitted, preserving the in-progress entry. Restart the watch/debug host
before browser verification. No financial test entries were retained.


## 17. Owner clarification — enhance member share-capital recovery

The user calculates any additional member shares needed to match their exposure as a
surety for another member. This supersedes section 16's upper limit for MS only.

- On a share-capital-applicable scheme, Modify on SHARE CAPITAL (Member) accepts an
  amount above this sanction's calculated member shortfall. SS remains limited to its
  calculated shortfall. Deductions stay non-negative, member/ledger identities remain
  server-owned, and the existing positive-net-proceeds check still applies at save and
  disbursement. MS cannot exceed the gross loan amount.
- Example from the owner: member 04033 holds 22000, has selected outstanding principal
  220000 and is borrowing 12000. Automatic target is 23200 and automatic MS is 1200.
  The user may select MS 10700 to cover their matching exposure as surety to 04173.
  The resulting held shares after posting are 32700 and net proceeds are 1300 if there
  are no other recoveries. Do not infer a different amount from the narrative arithmetic;
  the expressly entered recovery of 10700 is authoritative.
- Preserve automatic target/shortfall and the user-selected amount separately in the
  existing version-3 snapshot/fingerprint. Get Recoverables, saved sanction, Office Note
  print/PDF/Excel, disbursement and voucher reprint retain that selected enhancement.
  Restore calculated deductions returns MS to the current calculated shortfall. No schema
  or snapshot-shape change is needed, and no automatic cross-member exposure calculation
  is introduced.


Verification: solution build passes. The rollback-only integration harness passed 87 checks,
including the owner's exact 1200 -> 10700 enhancement, preserved original calculation,
positive-net enforcement, sanction save, saved Office Note, disbursement net 1300,
resulting member share balance 32700 and posted voucher reprint. All test financial and
fixture changes were rolled back. Twenty-one page/component/export checks passed,
including the actual Apply method and repeated Get Recoverables retaining 10700; rendered
PDF/XLSX samples show calculated 1200 and selected 10700. A signed-in browser verification
could not be completed in this run (the new local tab failed to load; an unauthenticated
HTTP request returned 401). No schema or local connection-settings change was made.


## 18. Owner clarification — enhance surety share-capital recovery

The user also permits increasing SHARE CAPITAL (Surety) above its calculated shortfall,
using the same Modify action as for member shares. This supersedes section 17's SS cap.

- Both applicable MS and SS deductions may be increased, reduced or cancelled. Each is
  non-negative and no greater than the gross loan amount; their combined amount and all
  other recoveries must leave positive net proceeds at save and disbursement.
- SS enhancement is allowed only for a selected current scheme requiring surety matching
  (MatchShareCapital = 1), with the registered, distinct open surety validated as before.
  Excluded/no-match/member-only schemes cannot acquire an SS deduction through an override.
- Original automatic targets and shortfalls remain separate from user-selected recovery
  amounts in the existing version-3 snapshot/fingerprint. Save and disbursement validate
  the selected amount and retain the correct member and mapped ledger. Surety enhancement
  credits the surety's shares. Office Note Print/PDF/Excel and voucher reprint show the
  enhanced recovery. Repeated Get Recoverables retains the choice; Restore reverts to the
  calculated deductions. No schema or snapshot-shape change is required.


Verification: solution build passes. Ninety-nine rollback-only banking checks passed,
including surety enhancement above automatic shortfall, paise retention, combined-net
validation, saved calculation/Office Note, actual disbursement, correct surety credit and
separate MS/SS voucher reprint. All fixture and financial writes were rolled back.
Twenty-six page/component/export checks passed, including actual Apply and repeated fetch
retaining enhanced SS. PDF and XLSX samples were rendered and visually checked: original
SS 1200 and user-selected 10700 appear separately, and the recovery total uses 10700.
Authenticated browser verification remains pending. No schema/connection-setting change.

## 19. Owner clarification — adopt share matching at sanction

- Sanction determines borrower and surety share matching under the scheme and approves the
  `MS` and `SS` recoverables. Disbursement posts the saved deductions to their saved members
  and ledgers. Preview and final posting use the saved rows, including on older pending sanctions.
- One batch can include any of the selected ECS loan schemes and sanctions that share a borrower
  or surety. Each sanction retains its own loan and recovery entries. The bank payment is the
  sum of that borrower's net proceeds across the batch.
- Disbursement continues to check sanction status, the business day, existing-loan recovery
  amounts and later transactions, valid ledgers, positive net proceeds and voucher balance.
  Final posting locks the loan and accounting tables before allocating IDs and writes the full
  batch in one transaction.

## 20. Owner clarification — add member share capital when no shortfall is calculated

- A member and their surety may be sanctioned loans on the same day. The other member's
  undisbursed sanction is not in the posted principal, so the calculated MS can be zero even
  though more shares are needed to match that exposure. With no MS row there was nothing to
  Modify (§17), and Add refused the share-capital ledger.
- On the Recoverables tab, Add with the mapped share-capital ledger now records the amount as
  the member's reviewed `MS` choice, with the limits of §17: a share-capital-applicable scheme,
  no more than the gross loan, and positive net proceeds. If an MS row is already listed, the
  user is directed to its Modify action. SS cannot be added this way.
  (Spec 43 §4.4 changed this: SS can be added through the "Share Capital — Surety member" deduction in matching mode 1.)
- The amount is the operator's. The calculation still does not include undisbursed sanctions.
- Example: member 03674, surety 03685, gross loan 22000, required 43290, held 51000, so the
  calculated MS is 0. Adding 2000 gives MS 2000, net proceeds 20000 and shares of 53000 after
  disbursement.

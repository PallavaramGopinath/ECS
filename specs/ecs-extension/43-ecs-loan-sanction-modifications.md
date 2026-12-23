# 43 — ECS Loan Sanction: Modifications

**Status:** accepted and developed, 23-12-2026. Tested on a copy of `ECS`, on the server and in the browser (section 7). Run [43-ecs-loan-sanction-modifications.sql](43-ecs-loan-sanction-modifications.sql) on every
ECS database **before** deploying the code.

Page: `/ecs-loan-sanction` (`Infin8.Coapp.UI.Client/Pages/Products/ECSLoanSanction.razor`). Builds on
[06-ecs-loan-sanction.md](06-ecs-loan-sanction.md), [08-ecs-loan-sanction-modifications.md](08-ecs-loan-sanction-modifications.md)
and [38-sharecapital-on-ecs-loans.md](38-sharecapital-on-ecs-loans.md).

Counts in this document come from a read-only check of the local `ECS` database (branches 11005 and 1429).

## Summary

| # | Requirement | Today |
| --- | --- | --- |
| 1 | A non-operative (dormant) member, `memberstatus = 2`, cannot be sanctioned a loan | `memberstatus` is never checked |
| 2 | Rate of Interest and Penal Rate cannot be changed by the user | Both boxes are editable, and the server saves whatever is sent |
| 3 | A surety can stand for one member only | No check. The same surety can be given to any number of members |
| 4 | The Recoverables ledger list shows only the ledgers set up for sanction deductions, each marked member or surety | Every ledger except cash and bank is listed (about 150 to 180), and every manual row is posted to the borrower |

Each rule is enforced on the server as well as on the page. Section 6 lists the decisions, section 7 what was built and tested.

---

## 1. Dormant members

### Rule

A member with `mem_master.memberstatus = 2` cannot be the borrower. The other status values are not affected (Decision D1).

Dormant members are common: 549 open members in 11005 and 835 in 1429. One dormant member in each branch still has an
ECS loan outstanding. Those loans are not touched.

### Behaviour

| Where | Change |
| --- | --- |
| Typing a Member No, or choosing from the search | The member is not loaded. Message: "Member {no} {name} is non-operative (dormant). A loan cannot be sanctioned." Member No stays editable |
| Member search list | Dormant members still appear, so the clerk sees the reason instead of "not found" |
| Save Sanction (new and modify) | Refused with the same message, even if the member became dormant after the page was opened |
| Sanction list, view, Office Note | No change. Old sanctions of dormant members still open and print |

### Implementation

- Check in `EcsLoanSanctionHandler`: `GetMemberAsync`, `GetSelectedMemberAsync`, `GetSchemeDefaultsAsync` and `SaveCoreAsync`.
- Add the status to `SuretyLoanSanctionDataVM`, filled in `BuildMemberDataAsync`.
- Do **not** put the check in `GetMemberByIdAsync`. The view of an old sanction uses it.
- `SearchMembersAsync` is shared with the Member Dashboard, so it is left alone.

---

## 2. Rate of Interest and Penal Rate

### Rule

Both values come from the loan's interest template (`loan_roi_template`, latest `wef` on or before the business date). The
user sees them but cannot change them.

### Behaviour

- Both boxes on the *Loan & Eligibility* tab are disabled.
- On save, the server reads the template again and stores **its own** values. If they differ from what the page showed, the
  save is refused: "The interest rate has changed. Select the loan again."
- **No template, or a zero rate:** today the page says "Enter ROI and penal rate". The user can no longer do that, so the
  loan cannot be selected. Message: "Interest and penal rates are not set for {scheme} as on {date}. Ask an Admin to set them
  in the loan interest template" (`/roitemplate-loan`). Nine of the ten ECS loan schemes have both rates. The tenth is a second
  "SURETY LOAN" in 11005 (scheme 110050000001), which has no template, no loans and no sanctions. It would be blocked until
  its rates are set.
- **Modifying a sanction:** a modified sanction is re-dated to today, so it takes today's template rates and not the saved
  ones. If a rate has changed, the page says so and recalculates the instalment.

### Implementation

- `ROI_NOT_FOUND` in `GetSchemeDefaultsAsync` becomes a blocking warning, and covers a zero rate.
- `SaveCoreAsync` calls `GetRoiAsync` and uses the result for the instalment, eligibility and `loan_sanction` values.
- `LoadSanction` must stop restoring `RateOfInterest` and `PenalRate`. `RecalculateInstalment` currently skips its work when
  only the rate has changed, so its check must include the rate.

---

## 3. One surety for one member

### Rule

A surety is **in use** when another member (not this borrower) has either:

1. an ECS loan (`loan_type = 1`) with principal outstanding, where that loan's sanction names the surety; or
2. a sanction awaiting disbursement (`loansanction_status = 'E'`) that names the surety.

A surety in use cannot be given to anyone else. The surety becomes free when that loan is fully repaid, or the pending
sanction is deleted.

Details:

- Loans with no sanction record (24 migrated loans in 11005) use the borrower's registered surety, `mem_master.suretymem_id`.
- Only schemes that require a surety count. EM LOAN in 1429 does not need one, so it neither uses up a surety nor is checked.
- The same surety may cover several loans of the **same** borrower.
- Two members may stand surety for each other. This is the usual arrangement (about 780 members in each branch).

### Why not simply "registered to one member only"

`mem_master.suretymem_id` also holds old links, including those of dormant members. Checking the loans blocks only a real
second liability:

| | 11005 | 1429 |
| --- | ---: | ---: |
| Sureties already standing for two borrowers with live loans | 2 | 0 |
| Active members who would be blocked today because their surety is in use | 12 | 11 |
| Active members sharing a registered surety with another active member | 22 | 30 |

Existing loans are not changed. The rule applies from the next sanction.

### Behaviour

| Where | Change |
| --- | --- |
| Selecting a loan | If the surety is in use: "Surety {no} {name} already stands surety for member {no} {name} (loan {no}). Choose another surety." Save stays disabled |
| Find Surety | Members in use are not offered. Neither is a member already registered as surety of another active member, so new sharing cannot begin |
| Save Surety and Save Sanction | Checked again on the server |

**Changing a surety.** The page can add a surety only when the member has none, and no other screen changes one. Without a
way to change it, the 23 members above could not get a loan. The same *Find Surety* box will therefore also open when the
registered surety is in use, and will replace `mem_master.suretymem_id` (Decision D3). Earlier sanctions keep the surety
recorded on them.

### Blank surety record

Many active members are registered to a dummy surety, `BrCode` + `0000000`: 116 in 11005 and 297 in 1429. In 11005 that id is
a real `mem_master` row with no number or name, so the page accepts it as a valid surety and a loan could be saved against a
blank person. It will be treated as "no surety", and the clerk is asked to find one.

### Implementation

- One repository query, `GetSuretyUsesAsync(borrowerId, brCode)`, returns every surety in use with the other borrower and loan or
  sanction. It serves the scheme check, the assignment and the save.
- `SuretyCandidates` gains the exclusions above, including the dummy id.
- `SaveCoreAsync` already runs under the sanction table locks, so two clerks cannot take the same surety together. Assigning a
  surety has no such lock today and must take one.

---

## 4. Sanction deductions

### 4.1 Table `loan_sanction_deductions`

| Column | Type | Meaning |
| --- | --- | --- |
| `id` | `numeric`, primary key | Branch code + 7-digit running number, as for other tables |
| `ledger_id` | `numeric`, not null | `fin_ledger.led_id` of the same branch |
| `deduct_from` | `varchar(1)`, not null | **`M`** = member (borrower), **`S`** = surety member |
| `is_active` | `boolean`, default true | Only active rows appear on the sanction page |
| `brcode` | `varchar(11)`, not null | Branch |
| `usr_id`, `yr_id` | `numeric` | User and year of the last change |

- `deduct_from` is the suggested name for your "Deduction from" field.
- `brcode`, `usr_id` and `yr_id` are additions. Both societies share one database, so `brcode` is required.
- `(brcode, ledger_id, deduct_from)` is unique. Share Capital can therefore appear twice: once for the member and once for the
  surety, with the same ledger id.
- Rows are switched off with `is_active`, never deleted.

The DDL will be in `43-ecs-loan-sanction-modifications.sql`. It must be run on every ECS database **before** the new code is
deployed.

### 4.2 Setup page

**ECS Loan Sanction Deductions**, `/ecs-loan-sanction-deductions`, under Administration → Products. ECS societies only.
An Admin can change it; a Maker or Checker can view it.

```
Ledger [ SHARE CAPITAL            v ]   Deduct from (•) Member ( ) Surety member   [Add]

Ledger                       Deduct from       Active
ENTRANCE FEES                Member            [x]      [Edit]
SALE OF BOOKS AND FORMS      Member            [x]      [Edit]
SHARE CAPITAL                Member            [x]      [Edit]
SHARE CAPITAL                Surety member     [x]      [Edit]
```

- The ledger list here holds the branch's live ledgers. It leaves out cash and bank ledgers, and the principal, interest and
  penal ledgers of loan schemes: a manual row on those would credit the ledger without updating any loan account.
- Adding a pair that already exists is refused. If that pair is inactive, the message says to make it active again.
- Changes apply to new entries only. Saved sanctions keep their own copy of the ledger and member.

### 4.3 Recoverables tab

- The Ledger list shows only active rows, as "SHARE CAPITAL — Member" and "SHARE CAPITAL — Surety member".
- The list value is the deduction `id`, not the ledger id, because one ledger can appear twice.
- If nothing is set up, the list is empty with the message "No sanction deductions are set up. Ask an Admin to add them." It
  does not fall back to all ledgers.
- The grid gets a **From** column (Member / Surety), so two rows of the same ledger can be told apart.
- A surety row is refused if the loan has no surety.
- Calculated rows (loan dues, pending deposits, sundry dues, calculated share capital) are not controlled by this table. They
  appear as they do today.

### 4.4 What is stored and posted

`loan_sanction_trn.mem_id` already exists on each deduction line, and disbursement already posts to that member. The change is
to set it from `deduct_from`; today a manual row always gets the borrower.

| Ledger chosen | Status | Posted at disbursement to the member or the surety |
| --- | --- | --- |
| Share capital | `MS` / `SS` | `mem_trn` and voucher line |
| Deposit ledger (thrift, FWD) | `D` | `deposit_trn` and voucher line |
| Sundry debtor / creditor (`led_sundry_type` 1 / 2) | `DTo` / `DBy` | `mem_trn` and voucher line |
| Any other ledger, e.g. Entrance Fees | `G` | Voucher line only, carrying the `mem_id` |

- **`G` ledgers have no `mem_trn` row**, today or after this change. Almost every sundry ledger falls here too: only one ledger
  in the two branches has `led_sundry_type` set (OTHER CONTINGENCY in 11005). Correct the type in Ledger Master if a sundry ledger must update a
  member's account.
- **Share capital keeps its spec 38 rules.** Choosing it fills the calculated `MS` or `SS` row instead of adding a second one.
  If the row is already there, the user is sent to its *Modify* button. `SS` is allowed only when the scheme matches share
  capital for member and surety. This replaces the line in spec 38 §20 that says `SS` cannot be added.
- The Office Note adds "(Surety)" to surety lines.
- `loan_eligibility.thriftdepositdue` will count the borrower's deposit rows only. A surety's go to `otherdues`.

### 4.5 Starting data

Based on the sanctions already in the 11005 data, the script will add these for each ECS branch (Decision D5):

| Ledger | Deduct from | Past use in 11005 |
| --- | --- | ---: |
| Share Capital | Member | 2,412 lines |
| Share Capital | Surety member | 1,434 lines |
| Sale of Books and Forms | Member | 4,128 lines |
| Entrance Fees | Member | 845 lines |

### 4.6 Implementation

- New slice: entity `Loan_Sanction_Deductions`, `DbSet`, repository, `UnitOfWork` wiring, handler, `Program.cs` registration,
  controller `api/ecssanctiondeductions`, page and menu row. The pattern is spec 38's setup page.
- `MenuMainHandler` hides that spec 38 link from non-ECS societies. The new link needs the same.
- `DeductableLoanRowVM` gains `Deduction_Id`. On save, the server looks up the active row for the branch and takes the ledger
  and member from it. A manual row without a valid `Deduction_Id` is refused.
- `GetLedgers` and `ResolveDeductionStatus` in `LoanSanctionController` are used only by this page. The new lookup replaces both.
- A missing table must say "Apply 43-ecs-loan-sanction-modifications.sql". Today any missing table is reported as the spec 38
  script.

---

## 5. Tests for acceptance

| # | Test | Expected |
| --- | --- | --- |
| 1 | Enter a dormant member's number, then choose the same member from the search | Not loaded, dormant message both times |
| 2 | Open the page for an active member, set the member dormant, then save | Refused |
| 3 | View and print an old sanction of a dormant member | Works as before |
| 4 | Select a loan | Rate boxes are filled and disabled |
| 5 | Send a different rate straight to the API | Refused, nothing saved |
| 6 | Modify a pending sanction after the template rate has changed | New rate and instalment, with a notice |
| 7 | Sanction member A with surety S, then select a loan for member B who has the same surety | Refused, naming A |
| 8 | Delete A's pending sanction and retry B | Allowed |
| 9 | A second loan for A with surety S | Allowed |
| 10 | A and B stand surety for each other | Both allowed |
| 11 | Member whose registered surety is the blank record | Asked to find a surety |
| 12 | Open the ledger list on the Recoverables tab | Only active set-up rows; a row made inactive disappears |
| 13 | Add Share Capital — Surety member and disburse | `mem_trn` row has the surety's `mem_id`; the voucher balances |
| 14 | Add Entrance Fees — Member and disburse | Voucher line has the borrower's `mem_id`; no `mem_trn` row |
| 15 | Open the setup page as Maker, and from a PCARDB branch | View only; not available |

The project has no automated tests. These are to be run on a copy of the `ECS` database.

## 6. Decisions

All recommendations were accepted on 23-12-2026.

| # | Question | Recommendation |
| --- | --- | --- |
| D1 | Block only `memberstatus = 2`, or every status except 1? Five open members have status 4 | Only 2, as you asked. Please confirm what status 4 means |
| D2 | May a **dormant member be a surety**? 36 active members in 11005 and 44 in 1429 have a dormant surety | Leave as it is, since you asked only about the borrower |
| D3 | May the clerk **change** a registered surety on this page when that surety is in use? | Yes. Otherwise 23 members cannot get a loan |
| D4 | Is a surety "in use" by live loans and pending sanctions (section 3), or by registration alone? | Live loans and pending sanctions |
| D5 | Are the four starting rows in 4.5 correct? Should Thrift Deposit or FWD be added? | Start with the four. An Admin can add more |
| D6 | If a member becomes dormant **after** sanction, should disbursement be refused too? | Not included. Say if you want it |

## 7. Implementation — 23 December 2026

- **Script:** `43-ecs-loan-sanction-modifications.sql` creates the table, the four starting rows per ECS branch and the menu row.
  It can be rerun; a rerun never reactivates a deduction. Applied only to the test copy `ecs_spec43_test`.
- **Setup slice:** `EcsSanctionDeductionsRepository`, `EcsSanctionDeductionsHandler`, `EcsSanctionDeductionsController`,
  `ECSLoanSanctionDeductions.razor`.
- **Sanction rules:** `EcsLoanSanctionHandler` and `EcsLoanSanctionRepository`. `AssignMissingSuretyAsync` is now
  `AssignSuretyAsync`, and runs under a per-branch lock.
- **API:** `api/loansanction/ResolveDeduction/{deductionId}` replaces `GetLedgers` and `ResolveDeductionStatus`.

Details settled while building:

- Assigning a surety also refuses a member who is already registered to another active member, the same rule as the search.
- A sanction stores the surety's manual lines as "LEDGER (Surety)" in `receiptdescription`, so the Office Note needs no change.
- Share capital from the surety can be added only for a scheme that matches both members' shares (`MatchShareCapital = 1`).
- Get Recoverables keeps the rows added by hand, also when a saved sanction is reopened (decided 23-12-2026). A saved line does not
  record its deduction, so reopening matches it by ledger and member or surety. If that deduction is no longer active, the row stays
  and the save asks the clerk to replace it. Moved non-deductable loans and pending deposits must still be ticked again, and
  choosing another loan still clears the list.

**Tests.** `43-ecs-loan-sanction-checks.cs` runs the real handlers against a disposable database and writes to it; it refuses a
name that does not end in `_test`. All checks passed on 23-12-2026 for branch 1429. They cover the server side of acceptance
tests 1, 2, 5, 7 to 14, and the opening (not printing) of an old sanction in test 3.

**Browser check**, signed in as Admin of 1429 on the same copy: the setup page (make inactive and active, duplicate refused, menu
link), the dormant message, disabled rates, changing a surety in use, member and surety rows with the right `mem_id` on save, and
modifying a sanction after a rate change (new rate and notice), and keeping hand-added rows on Get
Recoverables, both before saving and after reopening. The Office Note opens for a new sanction, and its data loads for
an old sanction of a dormant member.

**Not checked:** test 15 (the setup page as Maker and from a PCARDB branch), and output on a printer.

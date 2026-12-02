# Recovery Appropriation — office selection and demand totals

**Page:** `/recovery-appropriation`

**Status:** Implemented and verified on the local `ecs_test` copy for branch 1429.

**Evidence:** Two supplied screenshots from branch 1429, business day 13-11-2026, plus the current page, API path, and ECS specs 13 and 13a.

## Observed issues

| Issue | Observation | Required result |
| --- | --- | --- |
| Repeated pay offices | PPR, GPR, and other offices appear three times under the same demand due 01-12-2026. The header says 27 offices, but the table renders repeated rows. | Each pay office appears once **per demand**, identified by branch, demand ID, and office ID. Counts reflect unique offices. |
| Open seems inactive | The page renders the selected office panel **below** the entire office table. Clicking Open can change a panel outside the viewport, especially when 27 offices occupy a long page. | Open visibly reveals the requested office, moves focus to its heading, and highlights only that office's row. A loading or error state is visible at the clicked row. |
| Unclear saved-office switch | The label does not explain its effect. | The default list shows pending and awaiting-check offices. Turning on **Show saved offices** also shows saved offices so a user can inspect them and, if permitted, delete a saved recovery. The switch does not save anything. |
| Two apparently conflicting lists | The filtered screenshot shows PPR in two periods. The pending demand due 01-12-2026 shows 111 members and ₹9,89,770. The saved demand due 01-11-2026 shows 114 members and ₹8,79,020. Its recovery was ₹8,70,384. The detail heading identifies the December PPR row. | Search and selection must stay in sync. The selected panel must always identify the same demand and office as the selected row, with clear labels for any different count or demand basis. |

## Findings before the correction

1. The office table renders every `mem_demand_status` row returned for a demand. `GetStatusRowsForUpdateAsync` filters active rows by branch and demand, but does not enforce one active row per office. `GetStateAsync` maps each status directly into a visible office row. The screenshot's identical triplets strongly suggest duplicate active status records, but the database must be checked before declaring that the cause. The demand calculation path creates one status per distinct office for a new calculation.
2. `OpenOfficeAsync` fetches the selected demand and office and updates `detail`; the detail card is rendered after all demand tables. There is no scroll or focus action. The API can also return an error, which appears at the top of the page rather than beside the clicked row.
3. `VisibleOffices` applies the office-name search and saved-office filter only to the table. It does not clear or hide `detail`, so the prior office can remain visible under a different search result.
4. The table's `Members` value counts distinct members with active `mem_demand` rows. The detail grid starts with all currently open members of that office, then adds members found in demand lines. The grid can therefore include open members with no demand. Both 111 and 114 in the screenshots were office-table counts from different months.
5. The table totals original `total_demand` from all active, non-stopped rows, including recovery-only `A`/`B` rows if present. An appropriated detail grid uses revised `total_demand2` for its demand lines; a pending detail uses original `total_demand`. Original and revised figures should be labeled separately. The two PPR amounts belong to different demand IDs.

## Proposed correction

### 1. Resolve repeated status rows safely

- Inspect active `mem_demand_status` grouped by `(brcode, demand_id, office_id)` and compare the IDs, appropriation flags, saved flags, voucher IDs, and audit fields of every repeated group. Also check whether repeated display names represent distinct office IDs in `refer_data`.
- If duplicate active records exist, reconcile them in a **reviewed, branch-scoped data script**. Do not simply choose the first row or delete records with a saved recovery or voucher. Block appropriation, save, and delete for any unresolved duplicate group with an actionable error.
- Make the state response unique by demand ID and office ID after data reconciliation. Add a database uniqueness safeguard for active status rows if compatible with the existing schema and live data. Recalculate the header and “pay offices to recover” count from unique office keys.
- Preserve separate rows for the same office in genuinely different demand periods; show the demand due date prominently.

### 2. Make Open visible and unambiguous

- On Open, show an in-row loading state. After a successful response, bring the selected detail card into view and focus its heading. Place an API failure message next to the selected row as well as in the page alert.
- Bind the detail panel visibly to **office name + office ID + demand due date**. Keep the selected-row highlight synchronized with that key.
- When search or the saved-office switch excludes the selected office, close the detail panel or clearly mark it as outside the current filter. Prefer closing it to prevent an office mismatch.

### 3. Explain the saved-office switch

- Add concise helper text: “Include offices whose recovery was saved. Open one to view its voucher or delete it if allowed.”
- Keep the default off and keep the “to recover” count limited to pending or awaiting-check unique offices. When on, label the table count as “shown” and distinguish it from “to recover.”
- Preserve the existing server-side role and later-transaction checks for deleting saved recovery.

### 4. Reconcile member and demand figures

- Define and label two counts where needed: **members with demand** (distinct members on non-stopped demand lines) and **open office members** (the current open roster).
- The pending grid and both specimen formats show one row per distinct member with an active `mem_demand` row for the selected branch, demand and office, excluding status-2 memberships. An active member with only manually stopped lines appears with zero original demand.
- Use one shared branch-, demand-, and office-scoped set of non-stopped `L`, `D`, `S`, and `R` demand lines for the table's original demand total, the detail's original total, the upload preview, and the specimen sheet. Exclude `A`/`B` recovery-only lines from demand totals.
- For an appropriated office, display **original demand** and **revised demand at recovery date** separately. Do not silently substitute `total_demand2` for `total_demand` under one generic “Demand” label.
- Reconcile the reported PPR figures only after capturing the exact demand ID and office ID for both displays. If those keys and the amount basis match, any difference is a defect to trace to source lines before a financial correction is made.

## Acceptance checks

1. With the supplied branch and demand, each office appears once. PPR has one row; the unique office count matches the table.
2. Clicking PPR Open brings **PPR** detail into view and identifies its office ID and demand due date. Searching for PPR never leaves TRIVENDAR KOIL detail below the PPR result.
3. Turning on **Show saved offices** adds saved rows without duplicating existing ones; turning it off removes them from the list and closes a hidden selection. Saved recovery access and deletion continue to follow role and transaction guards.
4. For a pending PPR office, the table, detail original total, specimen, and upload preview agree to the paise for the same demand and office. If revised demand exists, its distinct amount is labeled and traceable to `*2` lines.
5. Member counts use their stated definitions. Check the same demand period when comparing demand members with the open roster.
6. A repeated active status, conflicting voucher, or inconsistent office mapping produces a visible error and blocks financial writes until reconciled. Check Maker appropriation and Checker save against the same office key after cleanup.

## Implementation and verification on 1 December 2026

Branch 1429 had nine December offices with three active status rows each. For each office, only the row ID differed. All 27 rows were pending with the branch's empty voucher ID and empty approval and rejection history. The guarded SQL deactivated the 18 reviewed copies. The partial unique index enforces one active row per branch, demand and office. Other duplicate groups require separate review. [Repair and index](33-recovery-appropriation.sql)

| PPR, office 14290000006 | Demand ID | Members on non-stopped demand lines | Original demand | Recovery |
| --- | --- | ---: | ---: | ---: |
| 1 December 2026 | 14290000097 | 110 | ₹9,89,770.00 | Pending |
| 1 November 2026 | 14290000093 | 113 | ₹8,79,020.00 | ₹8,70,384.00 |

The current PPR roster contains 213 open office members. The detail grid and specimen also retain posted demand for members who subsequently closed. Those rows are marked closed and cannot receive a new recovery through the grid or upload.

Before repair, the handler returned one conflict per office and refused both appropriation and save. After repair, the running host showed nine offices to recover. Opening PPR focused its heading in the viewport. Searching for GPR closed the PPR detail. Showing saved offices exposed the November voucher, and hiding saved offices closed its detail.

The office list, member detail, CSV specimen and upload preview agreed on the December original demand. A Maker appropriated a test remittance and a different Checker saved it using session-private copies of the transaction tables. The same-user approval guard refused the Maker's attempt to save. A conflicting voucher blocked reversal, and a missing office mapping blocked save.

**Source references:** `Infin8.Coapp.UI.Client/Pages/RecoveryAppropriation/RecoveryAppropriation.razor`; `Infin8.Coapp.BusinessLogic/Concrete/EcsRecoveryHandler.cs`; `Infin8.Coapp.Repository/Concrete/EcsRecoveryRepository.cs`; `Infin8.Coapp.Repository/Concrete/EcsDemandRepository.cs`; `specs/ecs-extension/13-ecs-recovery-appropriation.md`; `specs/ecs-extension/13a-ecs-recovery-appropriation-modifications.md` (especially §§10–11).

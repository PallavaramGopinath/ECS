# PCARDB / ECS — Help & User Guide for Society Operators

**Review draft · 29 November 2026**  
**Audience:** Society Maker, Checker and Admin  
**Purpose:** Proposed content for a help site that opens in a separate browser window from the banking application. This file is for content review only; it does not create HTML pages or change the application.

> **Review note:** This guide describes the screens and workflows found in the current repository. Menu visibility depends on the society, role, branch data and installed database menu rows. Some reports and older screens need a live pilot before their instructions can be treated as final. The screenshot supplied with the request is a layout reference from another application; its product name and features are not part of this system.

## Proposed help-site layout

- Open **Help & User Guide** in a new browser window or tab, keeping the active banking screen available.
- Top navigation: **Home · Getting started · Your role · Members · Loans · Deposits · Transactions · Demand & recovery · Accounts · Payroll · Reports · Administration · Support · Reference**.
- Left navigation: module pages and tasks. Main content: short, numbered procedures. Right side: a table of contents. Provide search, a visible page title, a last-reviewed date and a link back to the application.
- Give each procedure a **Before you start**, **Steps**, **What to check**, and **If it is refused** section. Put the relevant role and screen name at the top. Use screen labels as shown in the app.
- Do not put customer records, real account numbers, passwords, or financial data in screenshots or search indexes.

## 1. Getting started

### Sign in and navigate

1. Open the application sign-in page. Enter **Username or Email**, **Password**, and the displayed captcha. Use the refresh button if the captcha is hard to read.
2. If you have a temporary invitation password, change it when prompted. A new society administrator must do this within two days of the invitation. Contact your society administrator for access problems.
3. From **Society Home**, use a module tile or the application menu. The available screens vary by role and society type. A missing menu item may mean the role lacks access or the menu setup is incomplete.
4. Check the society/branch and the business date shown by the application before entering transactions. If the business date has just changed, sign out and sign back in before starting new work.
5. Change your own password through **Change Password** when needed. Sign out when leaving the terminal.

**Do not share a login.** Maker and Checker actions must be attributable to different named employees. Never put a password in a support ticket.

### Roles at a glance

| Role | Main work | Key boundary |
| --- | --- | --- |
| Maker | Enter member, accounting and employee transactions; prepare supported loan and deposit work; initiate items for review. | Initiated financial transactions remain pending until Checker approval. |
| Checker | Open **Checker Dashboard**, review each pending item and approve or reject it. | Review the underlying account details and amount before approval; approval can recalculate current figures. |
| Society Admin | Maintain users, product setup, ledgers, mappings, reference data and day process; carry out Admin-only ECS demand tasks. | Admin access is scoped to the society branch. Configuration and business-day changes affect later transactions. |

Some pages allow more than one role. Access to a page does not itself mean every button on it is appropriate for that role. Platform onboarding and support desk roles are separate from society Admin.

### Standard Maker–Checker procedure

1. **Maker:** select the member or account, choose Receipt or Payment and Cash or Adjustment where applicable, enter the details, then inspect the calculated totals.
2. **Maker:** use **Initiate** or the screen's submit action. Record the staging reference. A pending item is not a posted voucher.
3. **Checker:** open **Checker Dashboard**, choose **Load Data**, select **Review**, and open each account line using **View**. Compare member, account, value date, receipt/payment direction, cash/adjustment, narration and total with the source document.
4. **Checker:** choose **Approve** only when the item is correct. Choose **Reject** for correction. A stale amount, closed account, pending duplicate, or business-date change may cause approval to refuse the item; return it to the Maker for a fresh entry.
5. After approval, verify the voucher and account/ledger view. Do not assume an approved Member Transaction can be deleted; the newer ECS RD flows have no post-approval delete action.

## 2. Members and share-related work

**Screens:** Society Home → Member Management; **Member Dashboard**, **Member Registration**, **Member Transactions**, **Dividend Calculation**.

- **Find a member:** use Member Dashboard or the member search in Member Transactions. Confirm member number, name and status before proceeding.
- **Admit a member:** open Member Registration; enter personal, contact, address, membership, nominee, bank/identity and document details. Check required fields and duplicates before saving. Confirm the assigned member number afterward.
- **Process member receipts/payments:** in Member Transactions, enter the member number, choose Cash or Adjustment, Receipt or Payment, then the account. The account-specific panel may open for shares, savings, deposits or loans. Review its totals before initiating.
- **Dividend:** the Admin Dividend Calculation page is a period-end function. Confirm the financial year, input data and approved society policy before calculation; reconcile the result to member/ledger reports before posting or distribution.

**Review needed:** Confirm the final society-specific share and dividend account names and the exact Member Registration approval path in a pilot database.

## 3. Loans and advances

### Loan products and rates — Admin

Open **Loan Products** to view, create or edit schemes, and **Rate of Interest for Loan Products** for rate templates. Check category, period, amount limits, rate and effective date before saving. ECS loans use the existing loan engine and are differentiated by scheme; do not infer product behavior from a scheme name alone. Some product categories differ between PCARDB, Housing and ECS societies.

### ECS loan sanction — Maker / Checker / Admin

1. Open **ECS Loan Sanction** and select the member and scheme. Enter the requested loan and surety details shown on the form.
2. Review eligibility, limits, repayment terms and calculated figures. Save the sanction using the page action.
3. Use **ECS Loan Sanctions** to find and review saved sanctions. Use the Office Note when required by local procedure.
4. Confirm sanction approval and any required supporting documents before disbursement. The Checker should compare the proposal, approved amount, scheme and member identity.

### ECS loan disbursement — Maker / Checker / Admin

Open **ECS Loan Disbursement** for an eligible sanctioned loan. Check the member, sanction, amount, payment account and voucher details. Review the preview, submit, and verify the posted loan and ledger entries. If the system reports changed figures or an ineligible loan, resolve the source condition before retrying.

### Loan receipt and recovery — Member Transactions

Choose the relevant loan receipt account on **Member Transactions**. For ECS **Loan Receipt**, the screen shows eligible loans and applies receipts to penal, interest and principal according to the current account rules. Check the allocation by loan before **Initiate**. The Checker must reopen the staged detail and verify the recalculated allocation on approval. A loan already present in another pending ECS recovery is locked until that item is resolved.

The app also contains jewel-loan, FD-loan, RD-loan and other legacy account components. Their availability depends on the society's account setup. Verify the exact account label and local procedure before using one.

## 4. Deposits and savings

### Product setup — Admin

Use **Term Deposit Schemes**, **Savings Bank Account Product** and **Term Deposit ROI Templates** to inspect or maintain schemes and rates. Confirm effective dates, maturity rules, ledger mapping and branch applicability before changing a live product.

### Member transaction procedures — Maker and Checker

| Account selected in Member Transactions | Maker action | Checker focus |
| --- | --- | --- |
| **Recurring Deposit New Account** | Select scheme, instalment, term, holders and nominees; review maturity preview; initiate the first instalment. | Holder eligibility, scheme, instalment, term and opening receipt. The displayed RD number may be provisional until approval. |
| **RD Receipt** | Select an open RD and enter the receipt; review instalments, pending amount and penal. | Exact RD, amount, penal allocation and duplicate pending receipt/refund. |
| **Recurring Deposit Refund** | Select eligible RD; review received amount, interest, penal and net payable. | Net payment, maturity/premature basis, liens, pending demand and disabled-row reason. Approval closes the RD. |
| **Loan on Recurring Deposit** | Select eligible RD collateral and enter the proposed loan amount. | Eligibility, loan value, due date, lien and payout. |
| **Recurring Deposit Loan Receipt** | Select loan against RD and enter a recovery. | Loan balance and split among dues before approval. |

The RD receipt and refund screens may show an account as blocked because of a lien, an unresolved demand, another pending transaction or missing rate setup. Read that reason before changing source data. Whole-instalment rules and the current-month grace treatment are applied by the app; use its calculated breakdown rather than a manual approximation.

Other savings, fixed deposit and term deposit account transactions are selected through the same Member Transactions host. Their visible components depend on account master data. Confirm the exact procedure and reversal controls during operator review.

## 5. Transactions, accounting and ledgers

- **Accounting Transaction:** select transaction type and ledger lines; check debit and credit totals, cash/bank details and narration. Submit for Checker review where the screen stages the voucher.
- **Transactions Dashboard / Slip:** find vouchers and inspect account and ledger entries. Use the voucher/slip view for post-approval reconciliation and receipt printing where available.
- **Ledger dashboards:** drill from a general ledger to month, date and slip views. Confirm branch, financial year, date range and opening/closing balance.
- **Ledger Master and Create — Admin:** create or amend a ledger only after checking the chart of accounts and mapping implications.
- **Bank, General and Suspense Mapping — Admin:** maintain the mappings used by vouchers and account flows. Verify the target ledger before saving; a wrong mapping can affect future posting.
- **Receipt printing:** print only after the transaction is approved and its voucher exists. Compare the printed amount and member/account reference with the posted entry.

If a voucher is missing, first check whether it is still in Checker Dashboard. Do not re-enter an item simply because it has not yet posted.

## 6. ECS demand, collection and recovery

These screens are for ECS societies and are sequence-sensitive. The society Admin runs the demand cycle; Maker/Checker access to recovery screens follows the deployed role setup. Use the branch business day and the intended demand due date.

### Monthly demand — Admin

1. Review member, loan, deposit and RD records before the cycle. Apply **Stop Demand** to eligible members before calculating if a documented hold is required.
2. Open **Demand Calculation**. Preview totals and exceptions, then save the calculation.
3. Reconcile the saved demand by office and account head. **Post** only after review. Posting recalculates and refuses changed figures.
4. Once any office recovery is appropriated, do not assume a posted demand can be deleted. Later demand and recovery states constrain deletion.

**Delete Demand for Expired Members** is an Admin correction screen for qualifying demand-only loan rows of a member already marked expired. Use it with a documented reason and verify the restored/deleted state. It does not replace general transaction reversal.

### Recovery appropriation — Maker / Checker / Admin

1. Open **Recovery Appropriation** and select the posted demand and pay office.
2. Enter or import member-wise remittance amounts. Check unknown members, duplicates, office and total remittance before appropriation.
3. Review how each member's amount was split across demand heads and any excess recovery. Save the office recovery using the correct debit ledger; bank remittance requires cheque/reference details.
4. Reconcile the saved voucher, debit total and member collections. Use the page's saved-office view to find a previously saved office.

**Recovery Refund** moves an allowed portion of a saved member recovery to the excess recovery ledger. It does not itself pay cash to the member. Use the separate payment procedure to return excess funds. The refund is allowed only while no later demand or later transaction blocks it; the Checker should verify the account and amount transferred.

## 7. Payroll, employees and provident fund

- **Employee Master — Admin:** maintain employee identity and employment details. Verify the employee record before pay setup.
- **Employee Transactions / Separation:** enter permitted employee account movements and separation details, then check any resulting approval or payroll effect.
- **Pay Info, Settings and Component Assignments:** establish pay period, component rules, earnings and deductions. Admin manages assignment screens; other roles may have read or transaction access according to the page.
- **Payroll, DA Arrears and Salary Arrears:** review period, employee selection, components, deductions and net pay before processing. Reconcile totals against staff reports and approved pay records.
- **PF Rate and Year-end PF Interest:** Admin/Checker should verify the approved rate, period and calculated interest before final posting.

**Review needed:** Payroll action names, approval sequence and pay-slip output need a live payroll pilot. An older pay-slip route exists in code and should not be promised as a final operator path yet.

## 8. Reports and dashboards

Use the relevant report group: **Accounts, Audit, Demand, Members, Loans, Jewel Loans, Term Deposits, Staff, General Body, Certificates, Income Tax, Personal Register**, or **EMI Schedule**. Choose report, branch/period and other filters, then compare the result with the underlying ledger or account. Dashboards provide summaries and drill-downs; they do not replace a posted voucher or signed reconciliation.

**Availability warning:** Report choices come from the database. Some migrated report entries do not yet have working datasets, and some source files are missing. PDF rendering depends on the deployed host environment. During review, mark each report as **verified**, **unavailable**, or **needs reconciliation** before publishing its help page.

## 9. Administration and day process

### Users — Society Admin

Open **User Management** to create, edit, deactivate or reactivate users for your society. Assign only the required role. A temporary password must be sent through an approved channel; the user must change it within two days. An Admin cannot change their own account through this page, change a platform onboarding account, or remove the society's last active Admin. Deactivation ends existing sessions.

### Calendar and business day — Admin

Use **Calendar Management**, **Day Begin**, **Day End** and **Create New Financial Year** in the approved operational sequence. Before Day End, reconcile cash, pending approvals, vouchers, demand/recovery and exception reports. After Day Begin, users should sign in again to obtain the new business date. Do not rely on a workstation's calendar date for a banking transaction.

### Reference and setup — Admin

Maintain **Reference Data**, **Area Master**, product schemes, ROI templates, ledgers and mappings under change control. Confirm the branch and effective date. Retain a record of the approved change and validate one representative transaction or report afterward.

**Platform-only onboarding:** **Society Admin Onboarding** is for the separate PlatformOnboarding role, not a society Admin. Its invitation and society directory process belongs in a separate platform guide.

## 10. Help & Support

The current **Help & Support** menu opens the ticket list, not this proposed user guide. For a problem, open **My Tickets**, select **Raise ticket**, choose the affected module, describe the steps and observed result, and attach a redacted screenshot if useful. Keep the ticket reference. Reply to support's questions and confirm or reopen the resolution from the ticket detail. Society Admins may see society tickets according to configuration. Support desk assignment and private notes belong to platform support roles.

Do not include passwords, full account numbers, Aadhaar numbers, member balances or unredacted financial documents in a ticket. For an urgent suspected posting error, follow the society's escalation procedure as well as raising a ticket. Ticketing is not a Maker–Checker approval.

## 11. Reference and common terms

| Term | Meaning for the operator |
| --- | --- |
| **Business date** | The branch's currently open banking day; it may differ from today's calendar date. |
| **Financial year** | The year selected by the branch day process for accounting. |
| **Staging / Initiate** | Maker's pending record awaiting review; it is not yet a posted financial voucher. |
| **Checker approval** | Review action that posts an eligible staged transaction; some figures are recalculated at this point. |
| **Voucher / Slip** | Posted accounting evidence to use for reconciliation and printing. |
| **Demand** | Amounts calculated and posted for the due period before office recovery. |
| **Appropriation** | Allocation of a received amount to due heads in the prescribed priority. |
| **Penal** | Additional amount calculated under the relevant product's rules. |
| **Lien** | Restriction on a deposit used as loan security. |
| **Excess recovery** | Amount held in the excess ledger pending its separate disposition. |

### Before publishing the HTML guide

1. Review role wording, local approval policy and society-specific account names with a Maker, Checker and Admin.
2. Walk through each procedure in a suitable development database, including a rejected/stale case. Capture redacted screenshots only after the wording matches the live labels.
3. Verify database menu rows and report availability for each society type. Mark unavailable features clearly.
4. Decide the help window's title, language needs (English/Tamil), search terms and support link. Then split this approved Markdown into module HTML pages and connect the application's Help & User Guide entry.

**Source basis for this draft:** `CLAUDE.md`, routed pages under `Infin8.Coapp.UI.Client/Pages`, and the later decisions/departures in `specs/ecs-extension/` (especially specifications 11–19 and 27–29). Where a section says “Review needed,” the repository does not provide enough evidence to promise an exact live procedure.

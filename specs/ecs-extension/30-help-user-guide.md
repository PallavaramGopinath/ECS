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

# 45 — Member Transaction: Modifications

**Status:** accepted and developed, 23-12-2026. Tested on a copy of `ECS` (section 7). Run
[45-member-transaction-modifications.sql](45-member-transaction-modifications.sql) on **every** database, PCARDB included, **before**
deploying the code.

Page: `/member-transactions` (`Infin8.Coapp.UI.Client/Pages/Member_Transaction.razor`). The Checker's page, `Checkerboard.razor`,
changes only to show the narration.

Counts in this document come from a read-only check of the local `ECS` database (branches 11005 and 1429).

## Summary

| # | Requirement | Today |
| --- | --- | --- |
| 1 | Search box for Member No, Per No or Member Name | Only an exact Member No can be typed. A Per No or a name finds nothing |
| 2 | Show the member type (A-Class / Associate) | Not shown, although the server already sends it |
| 3 | Bank account, Receipt: Issue Bank shows the selected ledger name. Payment: the user types the bank name | Issue Bank is always blank and always typed |
| 4 | Show the default narration for each transaction, in a text box the user can change | The narration is built at approval. The Maker and the Checker never see it before posting |

Only item 4 needs a database change (section 4).

---

## 1. Member search

### Behaviour

- A **Search** button beside Member No opens the search panel already used on ECS Loan Sanction and Member Dashboard.
- It finds part of a Member No, Per No, Member Name or Father's Name. It lists up to 50 matches, with an exact number match first.
- **Select** loads the member and closes the panel. The checks that follow are the same as today: a transaction already
  made today is refused, and an initiated one is reloaded.
- Typing an exact Member No and leaving the box still works.
- Search is disabled once a member is loaded. **Reset** enables it again.
- Closed and deleted members are not listed, because the page cannot load them today. Dormant members are listed, because they can
  still transact.

### Implementation

- Reuse `Components/MemberSearchComponent.razor`. It contains its own `<form>`, and a form cannot sit inside another, so
  the panel goes **above** the page's `EditForm`.
- Add a branch-scoped search endpoint to `MemberController`, with the branch taken from the claims, calling the existing
  `SearchMembersAsync`. The two existing endpoints do not fit: the sanction one refuses non-ECS branches, and the
  dashboard one includes closed members.
- Load the selected member by `mem_id`, not by typing the number back in, so the member chosen is always the one loaded.
  `GetMemberDetailsByMemIdAsync` has no branch filter, so the new call must add one.
- Split `handleMemNo` so that the typed number and the selected member share the same loading and checks.

---

## 2. Member type

### Behaviour

A read-only **Member Type** box is shown beside Member Name, and **Reset** clears it.

| `mem_master.membertype` | Shown as | Open members, 11005 | Open members, 1429 |
| --- | --- | --- | --- |
| 1 | A-Class Member | 1,285 | 1,883 |
| 2 | Associate Member | None | None |
| 3 | Non-Member | None | None |
| 4 | Staff | 2 | 3 |
| Any other value | Not set | 1 | 2 |

Neither branch has an associate member at present, so in practice the box will read "A-Class Member" for almost everyone.

### Implementation

- `MemberDetailsVM.MemberType` is already returned. Add it to `TransactionBy_Members` and set it when the member loads.
- Put the labels in one helper in `Infin8.Coapp.Utility`. `MemberListExport.TypeName` has the same list, but the page cannot
  reference that project.

---

## 3. Issue Bank

### Rule

In this system a bank entry on the **Receipt** side credits the bank ledger: the society pays out with its own cheque. On
the **Payment** side it debits the bank ledger: a cheque from outside is deposited. So your rule matches the accounting, and
it also matches the old data:

| Side | Entries | Issue Bank is the society's own ledger name | Blank |
| --- | --- | --- | --- |
| Receipt, 11005 | 6,623 | 5,701 | 920 |
| Receipt, 1429 | 7,049 | 6,452 | 538 |
| Payment, 11005 | 723 | 0 | 74 |
| Payment, 1429 | 1,987 | 20 | 21 |

On the Payment side the names are outside banks (AXIS BANK, HDFC BANK, ICICI and so on) or "NEFT".

### Behaviour

This applies to the account *Bank Ledger* (`acc_id` 11).

| Transaction type | Issue Bank box |
| --- | --- |
| Receipt | Filled with the selected ledger name, for example "CURRENT ACCOUNT WITH KCCB". Read-only. Changes when another ledger is selected |
| Payment | Blank. The user types the bank name, which is required as today |

- Changing between Receipt and Payment clears the account, ledger, cheque details and Issue Bank, so that a name from one side
  is not saved on the other. Today these stay on the screen.
- Cheque No and Cheque Date stay required on both sides.

### Implementation

- Fill the box when the ledger is selected (`GetLedgerBalance`), from the trimmed ledger name. Clear it in `handlerSelectAccount2`.
- The server applies the rule too. For account 11 with a receipt amount in an ECS branch, it looks up the branch's bank ledger
  and stores that name, whatever the page sent.
- The name must be set in **two** places: `staging_details.issue_bank_name` and `Issue_Bank_Name` inside
  `related_account_data`. Normal approval posts the one in the JSON. A member cancellation posts the column.
- Both saving routes need it: `StagingDetailsHandler.AddStagingDetails`, and `EditAdjustmentAsync` for entries added to a member
  cancellation.
- No column change is needed. Both name columns hold 100 characters, the same as the ledger name.

---

## 4. Narration

### How it works today

At approval, `TransactionsHandler.BuildAccountEntriesAsync` writes the narration of every voucher line (`fin_voucher_trn.voc_narr`,
100 characters) as the member followed by a reference:

> Mem No 1234, Per.No 56789, R KUMAR, Loan No: SL/2041

The reference is the loan, RD or FD number, or the cheque number. Anything the page sent is overwritten. This text prints in the
Day Book, the Chitta Book and the voucher.

### Behaviour

- **Before Initiate / Add Account:** once an account is chosen, a **Narration** box appears beside *Select Account*, for every
  account. It opens with the default narration, so the user can check and change it first. It is sent with the entry and
  saved with it. Choosing another account starts again from the default. The box is not shown for Member Deposit Payment.
- **After Initiate:** the *Transaction Details* list gets a **Narration** column with a text box on each line. Every account appears in this
  list, so one box covers both the ledger entries and the component screens (loan, RD, FD and others).
- The box opens with the default narration: "Mem No 1234, Per.No 56789, R KUMAR". A bank line also shows its cheque number.
- The user can change it. It is saved on leaving the box. Clearing the box brings the default back.
- The limit is 100 characters, the size of the voucher column. Line breaks become spaces.
- After **Make Transaction** the narration cannot be changed. If the Checker rejects the voucher, the Maker enters it again,
  as today.
- The Checker sees the narration in *Transaction Details* on the Checkerboard, read-only.

### What is posted

| Case | Voucher line narration |
| --- | --- |
| Not changed | Exactly as today |
| Changed | The user's text, followed by the reference if the text does not already contain it |

**The reference is added automatically** for two reasons. One transaction can post several lines, for example the principal and
interest of two loans, and each line needs its own loan number. A new RD or FD number is also allotted only at approval, so it
cannot be shown to the Maker. If the text and reference together exceed 100 characters, the text is shortened and the reference is kept.

Example: the user types "Part recovery of surety loan by cash". The lines are posted as "Part recovery of surety loan by cash,
Loan No: SL/2041".

**Not affected:**

- **The cash line.** One cash line covers all the transactions in the voucher, so it keeps the default member narration.
- **The Member Deposit Payment line** (`acc_id` 27). It settles many ledgers, each with its own narration, so its box is
  read-only. Other entries added to that cancellation can be changed.
- **Locker Allotment** (`acc_id` 55). It is entered on its own page and never reaches this list.

### The box before Initiate

- `MemberEntryNarrationBox` shows it. `Member_Transaction.razor` holds one `MemberEntryNarration` and cascades it to the account
  component, which sends `Narration = EntryNarration?.Edited` with its `DtoStaging_Details`. An unchanged default is sent as null.
- A new account component on this page must do the same, or the text typed in the box is lost.
- The box is a component of its own, so that typing in it does not re-render the account component being filled in.
- `MemberVoucherNarration` moved to `Utility`, so the page and the server build the default with the same code.
- `StagingDetailsHandler.NarrationText` cleans and limits the text, at Initiate and on a later change.

### Database

`45-member-transaction-modifications.sql`:

```sql
ALTER TABLE staging_details ADD COLUMN IF NOT EXISTS narration varchar(100);
ALTER TABLE staging_history ADD COLUMN IF NOT EXISTS narration varchar(100);
```

- An empty value means "use the default", so existing rows and other pages are unaffected.
- **Run it on every database, PCARDB included, before deploying the code.** Once the column is in the entity, every staging
  query fails on a database that does not have it.

### Implementation

- Add `Narration` to `Staging_Details`, `Staging_History` and `DtoTransaction`. Fill it in `GetStagingDataByStagingId`.
- `AccountTransactionVM.Narration` already exists but carries `Module_Name`, which the cancellation screens show as the ledger
  name. Leave it alone. Add new fields for the line id, the saved narration and the default.
- Add one endpoint in `StagingController` that saves the narration of one line. It takes the branch and user from the claims. It
  refuses a line that is not in status `I`, belongs to another branch, or was initiated by someone else (unless the user is
  Admin). It uses the same staging lock as the other draft changes.
- Build the final text in `MemberVoucherNarration`, so that the default and the changed text follow one rule. Apply it in:
  - `BuildAccountEntriesAsync`, for normal vouchers;
  - `PostProductAdjustmentAsync` and `PostLedgerAdjustment`, for entries added to a member cancellation.
- Copy the column to history in both places that archive staging rows: `CalendarHandler` and `CalendarRepository`.
- **Make Transaction** waits for a narration that is still being saved. If a save fails, it stops and shows the message.

---

## 5. Checks after development

There is no test project, so these are run by hand on a copy of `ECS`.

1. Search by part of a Member No, a Per No and a name. Select two members with similar names, one after the other, and confirm
   that the right one loads each time.
2. Confirm that a closed member is not listed, and a dormant member loads.
3. Member type shows for an A-Class member and a staff member, and clears on Reset.
4. Bank receipt: Issue Bank follows the ledger and cannot be typed. After approval, `fin_voucher_bank.fvb_bank_name` holds the
   ledger name.
5. Bank payment: Issue Bank is blank and required, and the typed name is posted. Switch from Receipt to Payment and confirm
   that nothing is carried over.
6. Approve a voucher with no narration changed, and confirm that every line is worded as before.
7. Change the narration on a loan recovery covering two loans, and confirm that each line has the text and its own loan number.
8. Change the narration on an RD New Account, and confirm that the allotted RD number is added.
9. Use a 100-character narration with a reference, and confirm that the reference is kept.
10. Add a bank entry and a changed narration to a member cancellation, then approve it.
11. Run Day End and confirm that the narration is in `staging_history`.
12. Confirm that Staff Transaction and Accounting Transaction still post as before.

---

## 6. Decisions

All accepted as recommended, 23-12-2026.

| # | Question | Decision |
| --- | --- | --- |
| D1 | For a bank receipt, can the user change the filled Issue Bank name? | No, read-only. It is always the society's own account |
| D2 | When the user changes a narration, is the loan, RD, FD or cheque number still added? | Yes, as in section 4. Otherwise it is lost from the Day Book whenever the user leaves it out |
| D3 | Is the default narration's wording right, or should it also name the transaction, for example "Loan Receipt"? | Keep today's wording. The books already print the ledger name |
| D4 | This page is shared with PCARDB. Which changes apply there? | Search, member type and narration for all societies. The Issue Bank rule for ECS only |
| D5 | Staff Transaction and Accounting Transaction also have an Issue Bank box. Should they follow the same rule? | Not in this change |

---

## 7. What was built and tested

- `45-member-transaction-checks.cs` runs on a disposable `*_test` copy and passes in full. It covers the narration rule, a
  recovery over two loans, a new RD, a member cancellation with an added bank receipt (branch 1429), and the Day End archive.
- Search, member type, Issue Bank, the narration refusals and unchanged vouchers were also tested through the running API.
- The Member Transaction page was driven in the browser: search and select, member type, Issue Bank on both sides, and a narration
  edited just before Make Transaction. The Checker page's Narration column was checked through its API only, not on screen.
- **Box before Initiate:** the checks above now send the narration with the entry (loan recovery, bank receipt in a cancellation).
  The page was run in a test harness against a copy of `ECS`: default shown, text sent and listed, and the box shown for the
  account components. It was not checked in a signed-in browser.
- **Cancellation entries** post the bare cheque number as the reference ("…, 990011"), as they did before this change.
- **Branch 11005 cannot cancel any of the 150 members tried.** The preview stops with "FAMILY WELFARE FUND: check the branch
  interest split and family welfare scheme ledger." This is set-up data, not part of this change.

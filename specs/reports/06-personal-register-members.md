# Personal Register to Members (report 84): statement PDF and flat-ledger Excel

Page `/reports-personal-register` (`Pages/Reports/ReportsPersonalRegister.razor`, reports_master group 11, report 84,
signatures Assistant / Secretary / President). **Print PDF** and **Download Excel** go to
`api/ReportsMember/GetPersonalRegister?…&export=pdf|xlsx`. The old `PersonalRegisterMember.rdlc` print stays on the same
action without `export`, and it still renders only on Windows.

## Why not the RDLC

The TSIS layout (`Ds_PersonalReg`) is 10.83 in wide with 1 in margins, so it spills past A4 and Letter landscape. It mixes
every account in one month-wise table, leaves out interest charged, penal and interest balances, prints loan demand rows
as near-empty lines, and drops any account with a balance but no movement in the period, such as share capital.

## Design

A4 portrait. Every member starts a new page, and pages are numbered within the member (`Page n of N`), so each statement
can be handed out on its own. The member's later pages carry a one-line strip
(`PERSONAL REGISTER TO MEMBERS · <No> <Name> (continued)`) in place of the society heading.

1. **Member and surety panel.** The surety's share capital is as on the to-date. A surety id that points at a blank
   placeholder row in `mem_master` (no number, no name; id `110050000000` in branch 11005) prints *No surety recorded*.
2. **Summary of accounts.** Two bands, *Share capital and deposits* (SC, DEP, RD, FD, DUEBY) and *Loans and dues* (LOAN,
   DUETO), each with a total row. Columns: Principal opening / received / paid / closing, then Interest, dividend and
   penal opening / charged or credited / received or paid / closing. For loans, the interest columns are interest +
   penal, since both are owed by the member. For deposits they are interest or dividend only, because deposit penal runs
   the other way. Any deposit penal still due is named in a note under the summary (*Penal due on deposits, not included
   above: …*). A closed loan, RD or FD (every closing nil) shows *closed* in its principal Closing cell.
3. **Month-wise receipts and payments.** Recovered from salary (share and deposits, loan principal, interest and penal,
   total), other receipts, paid to member. A month gets a row only when money moved. A check line follows the total:
   receipts = principal received + interest and penal received, and payments = principal paid + interest and dividend
   paid, each with `=` or `≠`.
4. **Account ledgers.** One table per section, with a band per account showing its opening balance (plus interest
   payable or due and penal due when non-zero). Then there is one line per date and voucher, in posting order. Rows
   with the same date and voucher are summed. Rows without a voucher (loan demand interest, interest credited, penal
   charged) join that day's salary recovery line, or else its first voucher line. So a demand prints with the
   recovery of the same day, while a payment on another voucher that day gets a line of its own: for 03483 on
   01-10-2026, *Interest paid 3,783* (VR/416-AR/357) and *Salary recovery 400* (VR/421-AR/362). All-zero lines are
   dropped. Columns: Date |
   Particulars | Voucher | Principal received, paid, balance | Interest charged or credited, received or paid | Penal
   charged, received.
5. **Signatures** from reports_master, kept with the last block above them.

Pagination: the panel and summary stay together. A table header repeats on a new page, and an account band repeats as
*(continued)*. A ledger band keeps its first two lines. A table cut by the page end or followed by a heading closes with
a medium rule. An empty selection prints one page: *No balances or transactions for members X to Y in this period.*

**Excel** is a flat ledger on one sheet. It has the house heading rows 1–5, a frozen header on row 6, and 18 columns:
Member No, Per No, Member Name, Section, Account, Account No, Date, Particulars, Voucher, then principal received / paid /
balance, interest charged or credited / received or paid / balance, and penal charged / received / balance. Each account
has an *Opening balance* row, its lines, and a *Closing balance* row with period totals and closing balances. Ids are
text, so leading zeros survive; dates and amounts are native values.

## Rules

`BusinessLogic/Concrete/PersonalRegisterBuilder.cs` is pure and DB-free. It takes the members, sureties, surety share
capital and movements already loaded by `ReportsMemberRepository` (`GetRegisterMembersAsync`,
`GetRegisterMembersByIdAsync`, `GetShareCapitalBalancesAsync`, `GetRegisterMovementsAsync`).

- An account is included when its principal, interest or penal opening is non-zero, or it moved in the period. A member
  with no included account is skipped.
- Receipts raise SC / DEP / RD / FD / DUEBY, while LOAN and DUETO run the other way. Money is rounded to 2 dp with
  `AwayFromZero`.
- **RD and FD interest.** A refund pays the interest at closure without an interest-credited row first. In `ecs_test`
  branch 1429, 331 of 608 RDs and 1 of 229 FDs pay more than was ever credited; no thrift deposit does. For RD and FD
  only, interest paid on a day beyond the balance credited so far counts as credited that day, in the opening and in
  the period. So interest payable never goes below nil, and a refunded RD closes, for example *credited 3,250 / paid
  3,250*. Without this rule, member 03483 showed five long-closed RDs with negative interest and a band total of
  −12,155.
- **Particulars.** A money row with `Voc_Type 2` (recovery appropriation) is *Salary recovery*. A `Voc_Rpt_No` starting
  `C` is cash; anything else is by transfer. The wordings are:
  - Loans: *Loan disbursed*; *Closed on renewal* (the closing voucher also disburses another loan of the member); *Cash
    repayment* / *Repayment by transfer*, with *, closed* when the loan closes; *Cash receipt* / *Receipt by transfer*;
    *Interest charged* (demand-only row); *Penal charged*.
  - Deposits: *Refunded, closed*, *Share refund*, *Withdrawn*, receipts, *Dividend paid* / *Interest paid*, *Penal
    received*, *Dividend declared* / *Interest credited*, *Penal charged*.
  - Anything else is *Adjustment*.
- **Month table.** Money in is principal received + interest received + penal received for loans, and principal
  received + penal received for deposits. Paid to member is principal paid + deposit interest or dividend paid. Salary
  and other receipts are split by `Voc_Type 2`.
- **Order.** SC, DEP, RD, FD, DUEBY, LOAN, DUETO; then by name and account number.

## Departures from TSIS

- Fixed deposits (`TDSchemeType "F"`, module `FD`) are added. TSIS printed only RDs. The RDLC path picks them up too
  (`ModuleOrder`, `receiptRaises`, `TD_Id` in `ReportsMemberHandler`).
- Accounts with a balance but no movement in the period are shown.
- Rows of one date and voucher are merged, and loan demand interest joins that day's recovery instead of printing as
  a near-empty row.
- Deposit penal is kept out of the summary's interest columns and named in a note.
- RD and FD interest paid without a prior credit is shown as credited on the payment.

## Code

- `Dto/PersonalRegisterStatement.cs`: the statement model.
- `ReportsMemberHandler.GetPersonalRegisterStatementAsync`: loads the data and calls the builder.
- `ReportServices/Exports/PersonalRegisterExport.cs`: PDF via SkiaSharp and workbook via `MemberRegister.Sheet`.
- `ReportsMemberController.GetPersonalRegister`: the export branch.
- `ReportsHandler.GetGroupReport(groupId, reportId, branch)`: new. `GetMemberReport` reads only group 1, and report 84
  is in group 11, so the export looks it up in group 11 for its name and signatures. An unset report returns
  `400 The personal register is not set up for this branch.`
- `ReportsRepository.EnabledReportDefinitions`: an ECS branch with no rows of its own in a group uses branch 11005's
  rows, for every group and not only Accounts (group 3). Branch 1429 has no group-11 rows. This is the same change as
  `1dfa49d` on `codex/profit-and-loss-statement`, copied line for line so the two branches merge cleanly. Without it,
  branch 1429 can neither list nor export report 84.

## Verification (branch 11005, database `ECS`, 4 December 2026)

All figures were checked against read-only SQL:

- **Member 002179, 01-04-2026 to 30-11-2026.** Deposits band: opening 2,92,962, received 12,040, paid 0, closing
  3,05,002, interest opening 27,944, interest closing 8,400. Loans band: opening 5,13,576, received 5,21,576, paid
  6,20,000, closing 6,12,000, interest closing 2,135. Months: salary 1,05,925, other receipts 4,71,167, paid 6,39,544.
  Both check-line sides show `=`. The loan renewal on 23-10-2026 prints *Closed on renewal* and *Loan disbursed* on the
  same voucher.
- **Range 002170–002190.** 4 of 21 members print (002170, 002178, 002179, 002190). SQL confirms that the other 17 have
  no balance or movement. 5 pages in all, each member numbered from 1.
- **Penal (002124, 2025-26), FD renewal (002544, 2015-16), deposit penal (003603, 002178).** Pagination, *closed*, the
  penal note and the placeholder surety print as described. The empty range prints one page.
- The workbook has a frozen row 6, `002179` stored as text, date serials, numeric amounts, and closing rows equal to
  the summary.

- **Member 03483, branch 1429, database `ecs_test`, 01-04-2026 to 13-11-2026.** Two pages. Every closing and period
  figure matches SQL:
  - share capital 34,500 (dividend 4,830 paid);
  - thrift deposit 96,100 (3,200 received, interest 3,783 credited and 7,449 paid);
  - family welfare deposit 46,485;
  - RD 40000787 refunded and closed (1,20,000 plus interest 3,250); RD 40000829 50,000;
  - EM loan 15001120 closed (20,000 received, interest 755); surety loan 11001590 33,400 (25,600 received, interest
    3,208).

  Month totals: salary 1,34,363 and paid to member 1,35,529; both check-line sides show `=`. After the RD/FD rule,
  every 11005 case above was unchanged account for account.

The in-app run (sign-in, Print PDF, Download Excel) is still to be done by hand. The RDLC **Print** always returns an
empty PDF on a Mac, which is what the page says when it reports "an empty PDF".

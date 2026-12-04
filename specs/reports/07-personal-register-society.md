# Personal Register for Society (report 85): office copy with the loan position

Page `/reports-personal-register` (`Pages/Reports/ReportsPersonalRegister.razor`), reports_master group 11, report 85,
signatures Assistant / Secretary / President. It has the same inputs as report 84 (member number range, from and to
date). **Print PDF** and **Download Excel** go to `api/ReportsMember/GetPersonalRegister?…&reportId=85&export=pdf|xlsx`.

TSIS printed report 85 from `PersonalRegisterSociety.rdlc` (`rptType` 2 in `frmReportPersonalRegister`), but the file
exists nowhere, in TSIS or here. So there is no RDLC print: the page hides **Print (RDLC)** for report 85, and the action
returns `400 The personal register for the society prints only as PDF or Excel.` when called without `export`.

## What TSIS had

`DatabaseReports.GetPersonalRegister` with type 2 added principal, interest and penal opening / calculated / paid /
closing to every row, and kept deposits that have only an opening balance. `GetPersonalRegisterSub` listed the
outstanding loans of the member (`Mem_Status` 1) and of the surety (`Mem_Status` 2): loan number, scheme, period,
instalment, outstanding, principal overdue, interest overdue, penal due and the instalment count. Its as-on date was
hard-coded to `2022-03-31`.

## Design

This is the report 84 statement (spec 06), drawn for the office on **A4 landscape** (table 786 pt wide, same margins).
Each member starts a new page, and pages are numbered within the member.

1. **Panel** in three columns:
   - **Member:** name, Member No, Per No, token, office, share capital, and loans outstanding.
   - **Surety:** name, Member No, Per No, share capital and loans outstanding, or *No surety recorded*. A placeholder
     surety counts as none, as in report 84.
   - **Stands surety for:** how many members name this member as surety, their numbers (as many as fit, then
     *+n more*), and their loans outstanding; or *No member names this member as surety*.
2. **Loan position as on the to-date.** Columns: Loan No | Scheme | Sanctioned | Period (months) | Instalment |
   Disbursed | Outstanding | Instalments demanded | Principal overdue | Interest due | Penal due. There are three bands:
   - *Member's loans*.
   - *Surety's loans · No Name*, only when there is a surety.
   - *Loans this member stands surety for*, only when someone names this member. Each row puts the borrower before
     the scheme. Dependants with no open loan are named on a closing line (*No loan outstanding: …*); above three,
     only their numbers are given.

   A band with no open loan prints *No loan outstanding.*
3. **Summary of accounts.** It has 13 columns: Account | Principal opening, received, paid, closing | Interest and
   dividend opening, charged or credited, received or paid, closing | Penal opening, charged, received, closing.
   Penal has columns of its own, so loan penal is not added into interest. Deposit penal shows where it belongs, so
   report 84's note under the summary is dropped. A penal closing prints only on an account that has penal. *closed*
   marks a closed account, as in report 84.
4. **Month-wise receipts and payments**, with the check line, as in report 84.
5. **Account ledgers.** These have 12 columns: Date | Particulars | Voucher | Principal received, paid, balance |
   Interest charged or credited, received or paid, balance | Penal charged, received, balance. The interest and penal
   balances print only on accounts that have interest or penal.
6. **Signatures.**

The panel, the loan position and the summary stay together when they fit. **Excel** is the same flat ledger as report
84, with every balance column (18 columns).

## Rules

The loan position comes from `PersonalRegisterBuilder.AddLoanPositions`, which is pure. It uses the loan_trn sums from
`ReportsMemberRepository.GetRegisterLoanTotalsAsync`: valid rows that are not deleted and are dated on or before the
to-date, with BrCode on every alias.

- **Outstanding** = Σ `Disb_Amt` − Σ `PrlColl_Amt`. **Instalments demanded** = rows with `Prl_Sched > 0`.
- **Principal overdue** = Σ `Prl_Sched` − Σ `PrlColl_Amt`. It is never below nil and never above the outstanding.
- **Interest due** = Σ `IntCalc_Amt` − Σ `IntColl_Amt`, and **penal due** = Σ `PICalc_Amt` − Σ `PIColl_Amt`. Neither
  is below nil.
- A loan is listed while its outstanding, interest due or penal due is above nil. `IsAccountClosed` is not used:
  repaid loans in branch 11005 still carry `false`.
- **Dependants** (`GetRegisterDependantsAsync`) are members, not deleted, whose `suretymem_id` is this member. The
  member itself and blank placeholder rows are left out.

## Departures from TSIS

- The as-on date is the to-date, not `2022-03-31`.
- Loans of the members this member stands surety for are added. TSIS showed only the member's and the surety's.
- *Instalments demanded* counts rows with a principal instalment. TSIS's `Count(Prl_Sched)` counted every loan_trn row.
- Principal overdue is capped at the outstanding. Some 11005 loans have more principal scheduled than disbursed:
  002110's loan 1000580 has 1,26,272 overdue against 1,24,272 outstanding.
- Interest and penal balances run on every ledger line, and deposits with only an opening balance are included (as in
  report 84).

## Code

- `Dto/PersonalRegisterStatement.cs`: `SuretyMem_Id`, `MemberLoans`, `SuretyLoans`, `SuretyFor` and `GuaranteedLoans`
  on the member. Also `PersonalRegisterLoanPosition` and `PersonalRegisterDependant`. `Dto/PersonalRegisterSource.cs`
  has `PersonalRegisterLoanTotals`.
- `ReportsMemberHandler.GetPersonalRegisterSocietyStatementAsync`: builds the report 84 statement, then loads the
  dependants and the loan sums of members, sureties and dependants in one query.
- `PersonalRegisterExport.Write(…, forSociety: true)`: the `Document` geometry (page, table width, footer, body
  bottom) now follows the variant, and report 84 keeps the old values.
- `ReportsMemberController.GetPersonalRegister`: `reportId == 85` selects the society statement and layout.

## Verification (4 December 2026, read-only SQL)

- **Member 03483, branch 1429 (`ecs_test`), 01-04-2026 to 13-11-2026.** Four pages.
  - Own loan 11001590: sanctioned 12-05-2021, 77 months, instalment 3,200, disbursed 2,44,600, outstanding 33,400,
    66 demanded, nothing overdue.
  - Surety 03690 SUSINDRAN M: share capital 32,000. Loan 11001221: sanctioned 10-03-2020, 100 months, 3,300,
    disbursed 3,20,000, outstanding 65,900, 77 demanded.
  - Stands surety for 03485 (no loan outstanding) and 03690 (65,900).
  - Summary, months and ledgers match the report 84 figures in spec 06.
- **001554 (11005, 01-04-2026 to 30-11-2026).**
  - Loan 1000575: outstanding 13,493, principal overdue 13,493, interest due 32,533, penal due 1,542. These equal
    the summary's interest and penal closing.
  - Surety 000661 has no loans. None of the 3 dependants has an open loan.
  - The family welfare fund's penal, 5,197 rising to 5,932, sits in the penal columns.
- **002568.** Of 4 dependants, only 003499 has an open loan: 1003793, outstanding 5,04,681, interest due 5,787. The
  other three have repaid every loan.
- **Range 002170–002190:** 4 members, 8 pages. **Empty range:** one landscape page with the *No balances…* line.
- **Report 84 is unchanged.** The statements of all seven spec 06 cases are identical before and after, and its
  pages still print on A4 portrait.

The in-app run (sign-in, select *Personal Register for Society*, Print PDF and Download Excel) is still to be done by
hand.

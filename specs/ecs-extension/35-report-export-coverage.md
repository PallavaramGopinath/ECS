# Report exports for menu 11005007

The inventory uses enabled report options for branch 11005 in `ecs_test`. Staff can use **Print PDF** and **Download Excel** for every option below. Catalogue-backed exports use the layout definitions and report datasets. Demand and the transaction explorer use their browser print layouts.

## Menu routing

| Entry | Caption | Route | Options |
| ---: | --- | --- | --- |
| 1 | Accounts Reports | `report-accounts` | 7 |
| 2 | Member Reports | `report-member` | 15 |
| 3 | Fixed Deposit Reports | `report-termdeposit` | 14, group 4 |
| 4 | Final Accounts & Audit Reports | `report-audit` | 15 |
| 5 | Recurring Deposit Reports | `report-termdeposit` | 14, group 4 |
| 6 | Jewel Loan Reports | `report-jewelloan` | 8 |
| 7 | Income Tax Reports | `reports-certificate` and `reports-income-tax` | 3 member certificates (group 15), 4 society reports (group 14), verified for branch 1429 |
| 8 | Dividend Reports | `report-gb` | 5 |
| 9 | Employee Reports | `report-staff` | 4 |
| 10 | Loan Reports | `reports-loan` | 13 across groups 2, 7 and 16 |
| 11 | Loan Repayment Schedule | `utility-emi-schedule` | 2 instalment methods on report 126 |
| 12 | ECS Demand Reports | `reports-demand` | 6 |
| 13 | Account Transaction Explorer | `account-transaction-explorer` | 6 drill-down levels |

Entries 3 and 5 have distinct captions, the same route, and no distinguishing menu parameter. Each opens the same group 4 dropdown. On the loan page, the configured fixed-deposit-loan category contains three jewel-loan captions backed by Crystal file names. The table retains those captions. The recurring deposit, farm sector, non-farm sector, rural housing and SRTO loan categories expose no report option in this catalogue.

### Income Tax Reports

The two child forms under Income Tax Reports open their own report lists. Branch 1429 test exports were compared with independent queries of posted transactions and membership dates. For 1 April to 13 November 2026, the loan statement contained 986 loans, the share capital statement contained 1,118 member-ledger balances, and the as-on list contained 1,883 members. The member loan certificate showed the selected loan’s principal and interest repayments. For 1 April 2019 to 31 March 2020, the society FD statement contained 222 deposits. The FD loan and FD payment certificates reconciled to one secured loan and nine deposits respectively. Each selection produced a PDF and a printable workbook.

## Development checks

The solution build passed with 66 warnings and zero errors. On 3 December 2026, 95 selections produced 95 PDF/workbook pairs. PDFium opened every PDF and openpyxl opened every workbook. Direct controller and handler checks used a read-only PostgreSQL connection. Independent comparisons matched 25,243 projected worksheet rows to the report-source datasets, including 3,965 grouping or total rows containing a directly referenced sum. A separate comparison matched all 5,733 body and footer rows in the six demand views and six explorer levels to their worksheets. Headless Chrome printed those twelve Razor views.

For populated catalogue tables, the comparison evaluated direct fields, dates, first values and sums against the source records and checked row multiplicity. For fixed forms it compared labelled worksheet fields with the selected records. The PDF check confirmed text on every page and checked numerical worksheet values against the printed text. Column placement and complex conditional expressions still require visual comparison with a reference print. The three-page EMI schedule and wide DCB statement received a visual check. Selecting two posted fixed deposits produced a two-page PDF in each bond layout.

Most selections used October 2026. Historical periods supplied deposit openings and refunds, paid dividends, staff pay and the stop list. EMI inputs were ₹100,000 at 8.5% for 120 months and ₹120,000 at 0% for 24 months. The explorer used financial-year opening balances through 30 October 2026 and followed one ledger down to a voucher.

### Populated follow-up for 21 options

On 3 December 2026, all 21 options that returned empty selections in the first run produced populated PDFs and workbooks. The direct controller checks used branch 11005, a reporting period of 1–30 October 2026 or an as-of date of 30 October, and the same selection for both formats. Session-local tables in `ecs_test` held synthetic member, loan, ornament, deposit, lien and ledger records. The report catalogue came from the development database. The transaction was rolled back and the temporary tables were discarded.

All 21 workbooks and all 22 PDF pages opened. For the 19 layout-based options, 97 projected rows matched the report datasets, including 36 subtotal or total rows. For the two member-wise jewel summaries, the member list and grand total matched balances calculated from the fixtures. Printed financial detail and totals matched the workbook rows. The results below give the amounts in rupees and the page counts from the populated run.

Three corrections were retested. The final-accounts loan layout now uses period disbursements in its Payment column. The RD-loan schedule includes its loan type and reporting dates in the heading. The above-limit report determines eligibility and closure as of the selected date. A full repayment of 600,000 on 31 October left the 30 October report intact.

**Pending acceptance checks.** The available Mac was a Mac Studio with an M4 Max. Staff sign-in, Safari print preview and physical printing on the requested Mac mini M4 remain pending, including alignment on preprinted FD stationery. A Windows RDLC printout comparison and visual review of every page remain pending. Record these results in the [report export acceptance checklist](35-report-export-acceptance-checklist.md).

## Results by report option

The prior columns describe the original action on this menu. “RDLC” identifies a print action that depended on that renderer. “Browser” identifies an existing browser-print action. The Pages column gives the length of the tested PDF. Source rows count input records, including supplied opening or summary rows. Demand and explorer counts include displayed detail and footer rows.

### Accounts

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 31 | Ledger Name List | `LedgerName.rdlc` | RDLC | No | Yes | Yes | 4 | 148 source rows |
| 32 | Chitta Book | `ChittaBook.rdlc` | RDLC | No | Yes | Yes | 1 | 1 source row, 1 subtotal/total row checked |
| 33 | Day Book | `DayBook_BySlNo.rdlc` | RDLC | No | Yes | Yes | 6 | 88 source rows, 26 subtotal/total rows checked |
| 34 | General Ledger | `FinGeneralLedger.rdlc` | RDLC | No | Yes | Yes | 1 | 3 source rows, 1 subtotal/total row checked |
| 35 | Receipt and Charges | `FinReceiptAndCharges_LDB.rdlc` | RDLC | No | Yes | Yes | 2 | 40 source rows, 2 subtotal/total rows checked |
| 37 | Balance Sheet | `FinBalanceSheet.rdlc` | RDLC | No | Yes | Yes | 4 | 81 source rows, 2 subtotal/total rows checked |
| 38 | Loss and Profit Statement | `FinLossAndProfit.rdlc` | RDLC | No | Yes | Yes | 2 | 44 source rows, 1 subtotal/total row checked |

### Member

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 1 | Member Share Capital Date-wise | `MemberTransaction.rdlc` → `MemberTransactionStatementExport` | RDLC | No | Yes | Yes | 15 | 741 source rows, 733 members. Opening 2,72,89,710 + receipts 2,74,900 − payments 0 = closing 2,75,64,610, matching SQL. Was 53 pages. |
| 2 | Member Suspense Creditors Date-wise | `MemberTransaction.rdlc` → `MemberTransactionStatementExport` | RDLC | No | Yes | Yes | 1 | 21 source rows, 21 members in 2 ledgers. Ledger totals 9,633 and 8,67,231 and the abstract grand total 8,76,864 match SQL. |
| 3 | Member Suspense Debtors Date-wise | `MemberTransaction.rdlc` → `MemberTransactionStatementExport` | RDLC | No | Yes | Yes | 1 | 1 source row, 1 member. Grand total 24,131 matches SQL. Payments precede receipts, as in the RDLC. |
| 5 | Member Share Capital Outstanding - Mem-wise | `MemberTransactionOS.rdlc` → `MemberOutstandingExport` | RDLC | No | Yes | Yes | 15 | 733 source rows, 733 members. Grand total 2,75,64,610 as on 30 and 31 October matches SQL; 31 March 2026 gives 760 members and 2,80,17,930, also matching. Was 17 pages. |
| 6 | Member Suspense Creditors Outstanding - Led-wise | `MemberTransactionOS.rdlc` → `MemberOutstandingExport` | RDLC | No | Yes | Yes | 1 | 21 source rows, 21 members in 2 ledgers. Ledger totals 9,633 and 8,67,231 and the abstract grand total 8,76,864 match SQL. |
| 7 | Member Suspense Debtors Outstanding - Led-wise | `MemberTransactionOS.rdlc` → `MemberOutstandingExport` | RDLC | No | Yes | Yes | 1 | 1 source row, 1 member. Grand total 24,131 matches SQL. |
| 9 | Members Cancellation | `MemberCancellation.rdlc` → `MemberCancellationExport` | RDLC | No | Yes | Yes | 11 | Branch 1429, 01-04-2026 to 04-12-2026: 62 vouchers, 61 members, 585 lines. Payments 94,73,555 − recoveries 4,83,598 = net 89,89,957 = member suspense creditor 88,54,205 + cheque 1,35,752, matching SQL. The net no longer prints 0 when it is credited to the member suspense creditor. Was 13 pages in the generic export. |
| 10 | Members List | `MemberList.rdlc` → `MemberListExport` | RDLC | No | Yes | Yes | 27 / 49 | Branch 1429 as on 04-12-2026: 1,051 active A Class members; 1,883 active and non-active, both matching SQL. Band, total and member count per member type. Was 68 pages. |
| 11 | Member Register | `MemberRegisterExport` (own layout; `MemberRegister.rdlc` for Print (RDLC)) | RDLC | No | Yes | Yes | 2 / 69 | Branch 1429: member 03923, 38 source rows, totals match `mem_trn`; members 03900–03950, 41 members, 760 rows. Member No range, one member per page |
| 12 | Members Dividend and Interest on TD Pending List | `MembersDividendIntOnTDPendingList.rpt` → branch pending balances | No action | No | Yes | Yes | 40 | 1,299 source rows |
| 13 | FWS sharing with FWD Statement | `DepositFWDFWS.rpt` → `FWDFWS.rdlc` | No action | No | Yes | Yes | 1 | 2 members. FWD 330 + FWS 825 = 1,155. Inactive entry excluded. |
| 121 | Members Vouters List | `MemberVoutersList.rdlc` → `MemberVotersListExport` (A4 landscape) | RDLC | No | Yes | Yes | 60 | Branch 1429 as on 04-12-2026, minimum 100: 1,051 members, share capital 2,57,96,200, matching SQL. Aadhaar masked to the last four digits. The query now takes about 25 ms instead of 4.4 s. Was 95 pages. |
| 140 | Members' Address in A4 Sheet | `MemberAddress.rdlc` | RDLC | No | Yes | Yes | 733 | 733 source rows |
| 142 | Admission of New Membeers | `MemberTransaction.rdlc` → `MemberNewAdmission.rdlc` | RDLC | No | Yes | Yes | 1 | 7 source rows, 1 subtotal/total row checked |
| 144 | Member KYC | `MemberKYC.rdlc` | RDLC | No | Yes | Yes | 1 | 1 source row |

### Term deposit (entries 3 and 5)

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 39 | Recurring Deposit Register | `RecurringDepositRegister_New.rdlc` → `RecurringDepositRegister.rdlc` | RDLC file missing | No | Yes | Yes | 2 | 2 deposits, 3 source rows including an opening balance. Register totals 7,500 and 12,500. One deposit per PDF page. |
| 40 | Fixed Deposit Register | `FixedDepositRegister.rdlc` | RDLC | No | Yes | Yes | 1 | 2 source rows, 1 subtotal/total row checked |
| 41 | Fixed Deposit Outstanding - Mem-wise | `FixedDepositOutstandingMem_wise.rdlc` | RDLC | No | Yes | Yes | 1 | 4 source rows, 5 subtotal/total rows checked |
| 42 | Fixed Deposit Outstanding - FD-wise | `FixedDepositOutstanding.rdlc` | RDLC | No | Yes | Yes | 1 | 4 source rows, 2 subtotal/total rows checked |
| 49 | Term Deposit Payable | `TermDepositPayable.rdlc` | RDLC | No | Yes | Yes | 1 | 1 FD. Interest calculated 500, paid 125, payable 375. Detail, scheme total and grand total agree. |
| 51 | Recurring Deposit Outstanding - Mem-wise | `RecurringDepositOutstandingMem_wise.rdlc` | RDLC | No | Yes | Yes | 1 | 2 deposits in member order. Member subtotals 12,500 and 7,500. Total principal 20,000 and interest balance 165. |
| 52 | Recurring Deposit Outstanding - RD-wise | `RecurringDepositOutstanding.rdlc` | RDLC | No | Yes | Yes | 1 | 2 deposits in RD-number order. RD001 precedes RD003. Scheme and grand totals show principal 20,000 and interest balance 165. |
| 116 | FD Bond | `FDBond.rdlc` | RDLC | No | Yes | Yes | 2 | 2 source rows |
| 120 | New FD Received During The Period | `TDNewBetweenDates.rdlc` | RDLC | No | Yes | Yes | 1 | 9 source rows, 2 subtotal/total rows checked |
| 122 | Fixed Deposit Maturity Amount Payable | `TermDepositPayable.rdlc` | RDLC | No | Yes | Yes | 1 | 1 source row, 2 subtotal/total rows checked |
| 123 | Fixed Deposit OS for Individual | `FixedDepositOutstanding.rdlc` | RDLC | No | Yes | Yes | 1 | 1 source row, 2 subtotal/total rows checked |
| 147 | FD Bond on Plain Sheet | `FDBond_withHeader.rdlc` | RDLC | No | Yes | Yes | 2 | 2 source rows |
| 148 | FD Refund Between Dates | `TDRefundBetweenDates.rdlc` | RDLC | No | Yes | Yes | 1 | 9 source rows, 1 subtotal/total row checked |
| 149 | FD Received Between Dates | `TDNewBetweenDates.rdlc` | RDLC | No | Yes | Yes | 1 | 9 source rows, 2 subtotal/total rows checked |

### Final accounts and audit

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 71 | Members Share Capital F/A | `FAMemberTransaction.rdlc` | RDLC | No | Yes | Yes | 17 | 741 source rows, 2 subtotal/total rows checked |
| 72 | Members  Due To F/A | `FAMemberTransaction.rdlc` | RDLC | No | Yes | Yes | 1 | 1 source row, 2 subtotal/total rows checked |
| 73 | Members Due By F/A | `FAMemberTransaction.rdlc` | RDLC | No | Yes | Yes | 1 | 21 source rows, 3 subtotal/total rows checked |
| 75 | Jewel Loan Outstanding for F/A | `FALoanOutstanding.rdlc` | RDLC | No | Yes | Yes | 1 | 4 loans. Opening 790,000 + disbursed 400,000 − collected 190,000 = closing 1,000,000. |
| 76 | FD Loan Outstanding for F/A | `FALoanOutstanding.rdlc` | RDLC | No | Yes | Yes | 1 | 1 FD-backed loan. Opening 25,000 + disbursed 0 − collected 4,500 = closing 20,500. |
| 77 | RD Loan Outstanding for F/A | `FALoanOutstanding.rdlc` | RDLC | No | Yes | Yes | 1 | 1 RD-backed loan. RD heading and dates checked. Disbursed 12,500 − collected 1,250 = closing 11,250. |
| 78 | Staff Loan Outstanding for F/A | `FALoanOutstanding.rdlc` | RDLC | No | Yes | Yes | 1 | 2 source rows, 5 subtotal/total rows checked |
| 79 | Fixed Deposit Outstanding for F/A | `FATermDepositOutstanding.rdlc` | RDLC | No | Yes | Yes | 2 | 10 source rows, 2 subtotal/total rows checked |
| 81 | Dividend F/A | `FADividend.rdlc` | RDLC | No | Yes | Yes | 31 | 910 source rows, 1 subtotal/total row checked |
| 83 | Ledger Final Account Statement F/A | `FALedger.rdlc` | RDLC | No | Yes | Yes | 11 | 148 source rows, 22 subtotal/total rows checked |
| 86 | Recurring Deposit Outstanding F/A | `FATermDepositOutstanding.rdlc` | RDLC | No | Yes | Yes | 1 | 2 RDs. Opening principal 10,000 + receipts 10,000 = closing 20,000. Interest 60 + 356 − 25 = 391. |
| 113 | Staff Sundry Debtor Outstanding | `FAMemberTransaction.rdlc` | RDLC | No | Yes | Yes | 1 | 1 staff debtor, 2 source rows. Opening 1,400 + payments 300 − receipts 215 = closing 1,485. |
| 114 | Staff Sundry Creditor Outstanding | `FAMemberTransaction.rdlc` | RDLC | No | Yes | Yes | 1 | 1 staff creditor, 2 source rows. Opening 3,100 + receipts 520 − payments 405 = closing 3,215. |
| 115 | Loan Outstanding for F/A HL | `FALoanOutstandingHL.rdlc` | RDLC | No | Yes | Yes | 36 | 546 source rows, 3 subtotal/total rows checked |
| 150 | Interest Paid and Payable on Fixed Deposit | `FAIntPaidPayableOnFD.rdlc` | RDLC | No | Yes | Yes | 1 | 10 source rows, 1 subtotal/total row checked |

On 5 December 2026, all 15 enabled group-8 reports were rendered through the audit controller in the dividend A4 layout. The branch 1429 selection covers 1 April through 13 November 2026. Independent queries checked member and dividend balances, ledger receipts and payments, loan principal movements, and deposit principal and interest. The 986-loan schedule also reconciled interest and all six overdue ageing bands for every loan. The cash, asset, liability, income and expenditure selections together matched the all-ledgers selection for a mid-year period.

Branch 1429 had no qualifying jewel loans, RD-backed loans, fixed deposits or FD interest payable for the current selection. Historical branch data from 1 April through 31 July 2019 provided populated FD-backed loan, FD outstanding and FD interest examples, including 156 deposit accounts. Two separately labelled, rollback-only test cases provided populated jewel and RD-backed loan schedules. All 20 selections produced both formats. All 206 PDF pages and the printed Excel workbooks were checked. Each of the 91 printed pages in the largest loan workbook repeated its section's column headings.

### Jewel loan

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 99 | Jewel Loan Verification List | `JewelLoan_Verification.rdlc` | RDLC | No | Yes | Yes | 1 | 3 outstanding loans. 9 ornaments, gross 709 g, net 700 g and principal 1,000,000. Redeemed loan excluded. |
| 100 | Jewel Loan Stock Register | `JewelLoan_StockRegister.rdlc` | RDLC | No | Yes | Yes | 1 | 1 source row (stock summary only) |
| 101 | Jewel Loan Outstanding | `JewelLoan_Outstanding.rdlc` | RDLC | No | Yes | Yes | 1 | 3 outstanding loans. Disbursed 1,050,000, principal outstanding 1,000,000 and net weight 700 g. |
| 102 | Jewel Loan Overdue | `JewelLoan_Overdue.rdlc` | RDLC | No | Yes | Yes | 1 | 1 overdue loan. Principal 600,000 in the first ageing bucket. Current and fully repaid loans excluded. |
| 103 | Jewel Loan Above Maximum Limit | `JewelLoan_AboveLimit.rdlc` | RDLC | No | Yes | Yes | 1 | 2 loans for 1 member above the 800,000 limit. Total principal 900,000 as of 30 October, before the 31 October closure. |
| 105 | Jewel Loan Issue Register | `JewelLoan_IssueRegister.rdlc` | RDLC | No | Yes | Yes | 1 | 2 October issues. Sanctioned 400,000, gross weight 606 g, net 600 g. September issues excluded. |
| 106 | Jewel Loan Redemption | `JewelLoan_Redemption.rdlc` | RDLC | No | Yes | Yes | 1 | 2 collections. 1 full redemption of 140,000 and 1 partial repayment of 50,000. Principal collected 190,000. |
| 137 | Jewel Loan Claim | `JewelLoan_Claim.rdlc` | RDLC | No | Yes | Yes | 1 | 2 disbursements with ornament descriptions. Detail, grand total and amount in words agree at 400,000. |

### Dividend

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 56 | Dividend Calculation work sheet | `DividendWorkingSheet.rdlc` | RDLC | No | Yes | Yes | 77 | 1,798 source rows, 813 subtotal/total rows checked |
| 97 | Dividend Pending List | `DividendPendingYearWise.rdlc` | RDLC | No | Yes | Yes | 29 | 1,299 source rows, 11 subtotal/total row checked |
| 124 | Dividend Paid Statement | `DividendPaid.rdlc` | RDLC | No | Yes | Yes | 54 | 813 source rows, 814 subtotal/total rows checked |
| 128 | Dividend Pending List Mem-wise & Year-wise | `DividendPendingMemWise.rdlc` | RDLC | No | Yes | Yes | 66 | 1,299 source rows, 909 subtotal/total rows checked |
| 146 | Dividend Payment List | `DividendPaymentList.rdlc` | No action | No | Yes | Yes | 1 | 1 source row, 2 subtotal/total rows checked |

On 5 December 2026, all five enabled group-5 options were checked again with the A4 dividend statement layout and the same rows in Excel. The checks used branch 1429 in `ecs_test`. Each Excel detail row, subtotal and grand total matched an independent SQL query. Every PDF page opened with its branch and page number, and each printed grand total matched Excel.

| ID | Selection | Detail rows | PDF pages | Verified amount |
| ---: | --- | ---: | ---: | ---: |
| 56 | Calculation year 1 April 2024 to 31 March 2025, 14% | 2,775 | 116 | Dividend ₹34,56,680 |
| 97 | Pending by year on 13 November 2026 | 142 | 5 | ₹1,36,352 across 4 years |
| 124 | Paid from 1 April to 13 November 2026 | 1,159 | 69 | ₹34,56,680 |
| 128 | Pending by member on 13 November 2026 | 142 | 8 | ₹1,36,352 across 110 members |
| 146 | Voucher VR/115-AR/94 of 11 May 2026 | 1 | 1 | ₹2,394 |

Reports 97 and 128 follow the TSISWF dividend-year cutoff. They include verified calculations for dividend years ending by the as-on date and deduct verified payments through that day. They show positive balances per member and dividend year. A separate check as of 31 March 2025 matched ₹69,38,075 across 2,487 balances. The worksheet defaults to the latest available calculation year. The payment list restricts voucher choices and rows to the selected branch's posted dividends.

### Staff

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 66 | Pay Bill | `EmployeePayBill.rdlc` | RDLC | No | Yes | Yes | 1 | 4 source rows |
| 67 | Pay Bill Office Note | `EmployeePayOfficeNote.rdlc` | RDLC | No | Yes | Yes | 1 | 4 source rows |
| 87 | Employee Provident Fund Register | `EmployeePFRegister.rdlc` | RDLC | No | Yes | Yes | 1 | 17 source rows, 1 subtotal/total row checked |
| 131 | Salary for the Year | `EmployeeSalaryForYear.rdlc` | RDLC | No | Yes | Yes | 2 | 29 source rows, 2 subtotal/total rows checked |

On 5 December 2026, all four enabled group-6 reports were exported to PDF and Excel with the dividend statement layout. The pay bill and office note were reconciled to posted payroll for October 2026 in branch 1429 and September 2026 in branch 11005. Two historical partial-month slips were also checked for earned basic pay. The office note includes the society's PF contribution in the amount passed for payment.

For 1 April through 13 November 2026, independent queries against `ecs_test` matched the selected employees' PF openings, postings and closing balances in both branches. The annual reports matched all 26 posted salary records in branch 1429 and all 11 in branch 11005, including employee subtotals and branch totals. Each employee starts on a new printed page in both export formats.

### Loan

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 15 | Loan Sanction Office Note | `OfficeNote.rdlc` | No action | No | Yes | Yes | 1 | 6 source rows, 1 subtotal/total row checked |
| 16 | Loan Ledger | `LoanLedger.rdlc` | RDLC | No | Yes | Yes | 1 | 2 source rows, 1 subtotal/total row checked |
| 18 | Loan Outstanding Scheme-wise- Loan No-wise | `LoanOutstanding.rdlc` | No action | No | Yes | Yes | 20 | 533 source rows, 3 subtotal/total rows checked |
| 19 | Loan Outstanding Member-wise | `LoanOutstandingMem_Wise.rdlc` | RDLC | No | Yes | Yes | 64 | 533 source rows, 437 subtotal/total rows checked |
| 20 | Loan Overdue List Scheme-wise- Loan No-wise | `LoanOutstanding.rdlc` | No action | No | Yes | Yes | 4 | 63 source rows, 3 subtotal/total rows checked |
| 68 | JL Member wise Outstanding | `JLMembewiseOutstanding.rpt` → member-wise jewel balances | Crystal file sent to RDLC action | No | Yes | Yes | 1 | 2 members with 3 outstanding loans. Member balances 900,000 and 100,000 sum to 1,000,000. |
| 69 | Jewel Loan verification statement with ornaments | `JLVerificationStatement_ornaments.rpt` → `JewelLoan_Verification.rdlc` | Crystal file sent to RDLC action | No | Yes | Yes | 1 | 3 outstanding loans with ornament descriptions. 9 pieces, net 700 g, assessed value 4,900,000 and principal 1,000,000. |
| 70 | Member wise JL OS More than 8 Lakhs | `JLMemberWiseOutstanding.rpt` → member-wise balances above ₹800,000 | No action | No | Yes | Yes | 1 | 1 qualifying member with 2 loans totalling 900,000. The member with 100,000 was excluded. |
| 107 | Demand Collection And Balance | `LoanDCB.rdlc` | No action | No | Yes | Yes | 35 | 531 source rows, 3 subtotal/total rows checked |
| 108 | Loan Reimbursement Application (TSIS) | `LoanReimbursementApplication.rdlc` | No action | No | Yes | Yes | 1 | 1 source row, 1 subtotal/total row checked |
| 132 | Loan Outstanding Factory-Wise and Active Members | `LoanOutstanding.rdlc` → active-member balances by factory | No action | No | Yes | Yes | 9 | 431 source rows |
| 141 | Loan Disbursement (HSIS) | `LoanDisbursementHSIS.rdlc` | RDLC | No | Yes | Yes | 1 | 14 source rows, 2 subtotal/total rows checked |
| 157 | Staff Loan Outstanding | `LoanOutstanding_Others.rdlc` | RDLC | No | Yes | Yes | 2 | 2 source rows, 3 subtotal/total rows checked |

### Loan repayment schedule

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 126 | Equated monthly instalment | `UtilityEMI.rdlc` | RDLC | No | Yes | Yes | 3 | 120 source rows, 1 subtotal/total row checked |
| 126 | Equal monthly instalment | `UtilityEMI.rdlc` | RDLC | No | Yes | Yes | 1 | 24 source rows, 1 subtotal/total row checked |

### ECS demand

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| 22 | Demand vertical | `ReportsDemand.razor` | Browser | Yes | Yes | Yes | 85 | Matched 3,465 displayed rows |
| 23 | Demand horizontal | `ReportsDemand.razor` | Browser | Yes | Yes | Yes | 19 | Matched 734 displayed rows |
| 24 | Demand member-wise abstract | `ReportsDemand.razor` | Browser | Yes | Yes | Yes | 20 | Matched 740 displayed rows |
| 25 | Demand ledger-wise abstract | `ReportsDemand.razor` | Browser | Yes | Yes | Yes | 1 | Matched 5 displayed rows |
| 26 | Demand list for recovery | `ReportsDemand.razor` | Browser | Yes | Yes | Yes | 19 | Matched 734 displayed rows |
| 27 | Stop demand | `ReportsDemand.razor` | Browser | Yes | Yes | Yes | 1 | Matched 12 displayed rows |

### Account transaction explorer

| ID | Report option | Layout or catalogue reference | Prior PDF | Prior Excel | Print PDF | Download Excel | Pages | Development result |
| ---: | --- | --- | --- | --- | --- | --- | ---: | --- |
| — | Account groups | `AccountTransactionExplorer.razor` | Browser | No | Yes | Yes | 1 | Matched 22 displayed rows |
| — | Ledger balances | `AccountTransactionExplorer.razor` | Browser | No | Yes | Yes | 1 | Matched 2 displayed rows |
| — | Monthly activity | `AccountTransactionExplorer.razor` | Browser | No | Yes | Yes | 1 | Matched 7 displayed rows |
| — | Daily activity | `AccountTransactionExplorer.razor` | Browser | No | Yes | Yes | 1 | Matched 4 displayed rows |
| — | Vouchers | `AccountTransactionExplorer.razor` | Browser | No | Yes | Yes | 1 | Matched 4 displayed rows |
| — | Voucher detail | `AccountTransactionExplorer.razor` | Browser | No | Yes | Yes | 1 | Matched 4 displayed rows |

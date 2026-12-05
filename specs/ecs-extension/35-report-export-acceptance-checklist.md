# Report export acceptance checklist

Use this sheet to sign off the staff workflow for menu **11005007**, branch **11005**. The development checks exercised 95 selections directly. This checklist starts with all browser, printer and Windows results pending. The [coverage table](35-report-export-coverage.md#results-by-report-option) identifies the layout, page count and previous result for each selection.

| Record before starting | Value |
| --- | --- |
| Tester, date, build or commit on each host | |
| Development database or snapshot, branch, business day and financial year | |
| Signed-in staff role, browser and version | |
| Mac mini M4, macOS and Safari versions, printer model and paper stock | |
| Windows report server version, client browser and printer or PDF driver | |
| Evidence folder or run reference | |

Use matching builds containing commit `d320f0a` and the same development data on both hosts. The October reference uses 1–30 October 2026 for periods, 30 October for balances, and financial year 1 April 2026–31 March 2027. Enter only the filters shown by the selected report.

**Fixture availability.** The 21 populated follow-up cases used temporary tables that disappeared at rollback. A signed-in session cannot see them. To use the exact amounts below, arrange a browser-visible development copy containing equivalent posted records. Otherwise choose comparable posted records, record their IDs and dates, and work out the expected detail and totals from the register or vouchers **before** exporting. If a qualifying record or reference is unavailable, mark that comparison **Blocked** and name the missing input. An empty-result check can still be recorded separately.

## Signed-in browser checks

- [ ] Sign in as a development staff user with report access. Open all 13 captions through menu 11005007. Open **Fixed Deposit Reports** and **Recurring Deposit Reports** separately and compare the group-4 options. Under **Income Tax Reports**, export the three member certificates and four society reports in both formats. Match each certificate to the selected member and period, and compare the society totals to posted branch balances.
- [ ] For every row in the run sheet, choose the inputs, use **Print PDF**, then **Download Excel** without changing the selection. Open both. Check the selected member, date, branch or society, order, number of records, and applicable subtotals and grand total. For a browser-print view, use the print dialog to save a PDF for comparison.
- [ ] In Excel, sum an amount column and sort a date column in a copy. Check a leading-zero member number against the source and confirm its cell type is text. For a fixed form, match the labelled amounts, dates and identifiers to its selected record.
- [ ] Change a filter and repeat both actions without reloading the page. Use 51 then 52 for the two RD sort orders, or narrow a general ledger selection in 34. The refreshed PDF and workbook should both reflect the second selection. Exercise a valid empty selection and an incomplete required selection. Expect the page’s empty-state message or disabled control, with no previous report returned.
- [ ] On Demand, select a posted saved demand, then narrow the pay offices where offered. Both outputs should contain only the selected offices and their totals. In the explorer, use a result longer than one screen page, export from a later page, and reconcile against the full filtered list. Follow the same group, ledger, month, day and voucher in both formats.

## Mac mini M4 printing

Use Safari on the **Mac mini M4**. Open **Print PDF**, enter print preview, and send the cases below to the named physical printer. Record paper size, orientation and scale. Retain the paper or a scan with the run reference. Preview every page of the remaining portable PDFs digitally, including the last page of long reports.

| Paper check | Selection | Pass on paper |
| --- | --- | --- |
| ☐ Multi-page schedule | 126, Equated Monthly Instalment, ₹100,000 at 8.5% for 120 months. Print all pages. | Development PDF had 3 pages. Instalments 1–120 appear once and in order. Rows at page breaks remain intact. Final outstanding is zero and total payable is ₹148,773. |
| ☐ Wide financial table | 107, Demand Collection And Balance, October period, Thrift & Credit Society Loans. Print first, an interior and last page. | Development PDF had 35 pages. Both outside columns and numeric totals are legible. Continuation pages identify the columns. Final totals agree with Excel. |
| ☐ Browser-print layouts | 22, Demand vertical, posted demand due 1 November 2026. Also print a populated explorer voucher detail. | Demand group headings and the rightmost amounts fit. A member or office subtotal and the grand total match Excel. Explorer shows the selected voucher and postings. Navigation and filter controls stay off the paper. |
| ☐ Preprinted FD stationery | 116, FD Bond. Select two distinct posted FD vouchers. Print on plain A4 at actual size (100%) first, overlay it on the stationery, then print on test stock using the intended tray and settings. | One selected bond per sheet, in the selected output order. Bond number, holder, dates, principal, maturity amount and signature fields land in their printed boxes on both sheets. Record any offset in mm and its direction. |
| ☐ Plain-paper FD bond | 147, FD Bond on Plain Sheet. Use the same two vouchers and plain A4. | Two sheets carry their own heading and the matching holder, number and financial details. Text, borders and signature areas fit inside the printable area. |
| ☐ Grouped register | 39, both RD accounts in the populated case. Print both pages. | Each page identifies one RD and its transactions. The account subtotals are ₹7,500 and ₹12,500. No group label or amount is clipped. |

## Windows RDLC comparisons

- [ ] Point the signed-in Windows test session at **Infin8.Coapp.UI running on Windows**, on the same build and snapshot. Use **Print (RDLC)** to generate the independent reference and **Print PDF** to generate the portable PDF. Record the report option, actual layout from the coverage table and identical filters for the pair.
- [ ] Compare every page in reading order. Check title, society, period, group headings, column order, amounts and dates, multiline fields, repeated headers, subtotals, grand totals and signature blocks. Follow the last record before each page break into the next page. Record both page counts. A pagination difference needs an explanation and a check for lost, duplicated or clipped content.
- [ ] For 75–77, reconcile the Payment column to disbursements **inside** the period. In 76 the opening ₹25,000 has zero period payment. In 77 read the RD heading and both dates. For 103, compare 30 and 31 October at the ₹800,000 limit. The fixture member qualifies at ₹900,000 on the 30th and falls to ₹300,000 after the next day’s closure.
- [ ] Check mapped layouts explicitly. The catalogue historically named a missing RD register for 39 and the member transaction layout for 142. Record what **Print (RDLC)** actually opens. If the menu reference fails or opens the wrong form, log that separately. Use an independently rendered Windows copy of the mapped RD register or admissions layout for the visual comparison when available. For 69, compare against the mapped jewel verification layout. Compare 116 and 147 separately against their respective Windows forms. A renderer error for an offered RDLC is a failed or blocked reference check and belongs in the log.
- [ ] For **12, 68, 70 and 132**, use the member, loan or factory source totals as the reference. For **22–27 and all six explorer levels**, use the complete signed-in browser view and its totals. These selections have no RDLC action in this catalogue. Their Windows column is marked N/A. Record the alternative comparison in the browser result.

## Per-option run sheet

Use one row per selection. The Browser cell covers the PDF and Excel pair. The Windows cell covers the independent RDLC comparison. Replace each open box with **Pass**, **Fail** or **Blocked** and an evidence reference. Use the separate paper checklist above for physical sign-off. Counts below describe the original development selections. When using a different snapshot or record, write the source expectation and actual result in the run log. Source rows can include opening or summary records.

### Accounts

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 31 · Ledger Name List | Branch ledger list | 148 source rows | ☐ | ☐ |
| 32 · Chitta Book | October period | 1 source row, 1 subtotal/total row | ☐ | ☐ |
| 33 · Day Book | October period | 88 source rows, 26 subtotal/total rows | ☐ | ☐ |
| 34 · General Ledger | October period, one ledger with postings | 3 source rows, 1 subtotal/total row | ☐ | ☐ |
| 35 · Receipt and Charges | October period | 40 source rows, 2 subtotal/total rows | ☐ | ☐ |
| 37 · Balance Sheet | October period | 81 source rows, 2 subtotal/total rows | ☐ | ☐ |
| 38 · Loss and Profit Statement | October period | 44 source rows, 1 subtotal/total row | ☐ | ☐ |

### Member

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 1 · Member Share Capital Date-wise | October period | 15 A4 portrait pages, 733 members, grand total closing 2,75,64,610.00, signatures on the last page | ☐ | ☐ |
| 2 · Member Suspense Creditors Date-wise | October period | 1 page, 2 ledger totals and an abstract, grand total 8,76,864.00 | ☐ | ☐ |
| 3 · Member Suspense Debtors Date-wise | October period | 1 page, 1 member, grand total 24,131.00, Payments column before Receipts | ☐ | ☐ |
| 5 · Member Share Capital Outstanding - Mem-wise | 30 October balance | 15 A4 portrait pages, 733 members, grand total 2,75,64,610.00, signatures on the last page | ☐ | ☐ |
| 6 · Member Suspense Creditors Outstanding - Led-wise | 30 October balance | 1 page, 2 ledger totals and an abstract, grand total 8,76,864.00 | ☐ | ☐ |
| 7 · Member Suspense Debtors Outstanding - Led-wise | 30 October balance | 1 page, 1 member, grand total 24,131.00 | ☐ | ☐ |
| 9 · Members Cancellation | 1 Jan 2025–30 Oct 2026 | 984 source rows, 100 subtotal/total rows | ☐ | ☐ |
| 10 · Members List | 30 October, populated member type | 733 source rows | ☐ | ☐ |
| 11 · Member Register | One member with register entries | 24 source rows | ☐ | ☐ |
| 12 · Members Dividend and Interest on TD Pending List | 30 October balance | 1,299 source rows | ☐ | N/A |
| 13 · FWS sharing with FWD Statement | Select the posted October FWS/FWD period | 2 members. FWD 330 + FWS 825 = 1,155. Inactive entry excluded. | ☐ | ☐ |
| 121 · Members Vouters List | 30 October, populated member type and voter order | 734 source rows | ☐ | ☐ |
| 140 · Members' Address in A4 Sheet | Populated member type, A4 | 733 source rows | ☐ | ☐ |
| 142 · Admission of New Membeers | 1 Apr–30 Oct 2026 | 7 source rows, 1 subtotal/total row | ☐ | ☐ |
| 144 · Member KYC | One member with a KYC record | 1 source row | ☐ | ☐ |

### Term deposit (entries 3 and 5)

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 39 · Recurring Deposit Register | October period, select RD001 and RD003 | 2 deposits, 3 source rows including an opening balance. Register totals 7,500 and 12,500. One deposit per PDF page. | ☐ | ☐ |
| 40 · Fixed Deposit Register | 1 Jan 2014–31 Dec 2021, select a posted FD | 2 source rows, 1 subtotal/total row | ☐ | ☐ |
| 41 · Fixed Deposit Outstanding - Mem-wise | 15 Oct 2020 balance | 4 source rows, 5 subtotal/total rows | ☐ | ☐ |
| 42 · Fixed Deposit Outstanding - FD-wise | 15 Oct 2020 balance | 4 source rows, 2 subtotal/total rows | ☐ | ☐ |
| 49 · Term Deposit Payable | 30 October balance | 1 FD. Interest calculated 500, paid 125, payable 375. Detail, scheme total and grand total agree. | ☐ | ☐ |
| 51 · Recurring Deposit Outstanding - Mem-wise | 30 October balance | 2 deposits in member order. Member subtotals 12,500 and 7,500. Total principal 20,000 and interest balance 165. | ☐ | ☐ |
| 52 · Recurring Deposit Outstanding - RD-wise | 30 October balance | 2 deposits in RD-number order. RD001 precedes RD003. Scheme and grand totals show principal 20,000 and interest balance 165. | ☐ | ☐ |
| 116 · FD Bond | 1 Jan 2014–31 Dec 2021, same two posted FD vouchers | 2 deposits, 2 pages, one bond per selected voucher. | ☐ | ☐ |
| 120 · New FD Received During The Period | 1 Jan 2014–31 Dec 2021 | 9 source rows, 2 subtotal/total rows | ☐ | ☐ |
| 122 · Fixed Deposit Maturity Amount Payable | 14 Oct 2021 maturity balance | 1 source row, 2 subtotal/total rows | ☐ | ☐ |
| 123 · Fixed Deposit OS for Individual | 15 Oct 2020 balance, one FD holder | 1 source row, 2 subtotal/total rows | ☐ | ☐ |
| 147 · FD Bond on Plain Sheet | 1 Jan 2014–31 Dec 2021, same two posted FD vouchers | 2 deposits, 2 pages, one bond per selected voucher. | ☐ | ☐ |
| 148 · FD Refund Between Dates | 1 Jan 2014–31 Dec 2021 | 9 source rows, 1 subtotal/total row | ☐ | ☐ |
| 149 · FD Received Between Dates | 1 Jan 2014–31 Dec 2021 | 9 source rows, 2 subtotal/total rows | ☐ | ☐ |

### Final accounts and audit

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 71 · Members Share Capital F/A | October period | 741 source rows, 2 subtotal/total rows | ☐ | ☐ |
| 72 · Members  Due To F/A | October period | 1 source row, 2 subtotal/total rows | ☐ | ☐ |
| 73 · Members Due By F/A | October period | 21 source rows, 3 subtotal/total rows | ☐ | ☐ |
| 75 · Jewel Loan Outstanding for F/A | October period | 4 loans. Opening 790,000 + disbursed 400,000 − collected 190,000 = closing 1,000,000. | ☐ | ☐ |
| 76 · FD Loan Outstanding for F/A | October period | 1 FD-backed loan. Opening 25,000 + disbursed 0 − collected 4,500 = closing 20,500. | ☐ | ☐ |
| 77 · RD Loan Outstanding for F/A | October period | 1 RD-backed loan. RD heading and dates checked. Disbursed 12,500 − collected 1,250 = closing 11,250. | ☐ | ☐ |
| 78 · Staff Loan Outstanding for F/A | October period | 2 source rows, 5 subtotal/total rows | ☐ | ☐ |
| 79 · Fixed Deposit Outstanding for F/A | 1 Jan 2014–31 Dec 2021 | 10 source rows, 2 subtotal/total rows | ☐ | ☐ |
| 81 · Dividend F/A | October period | 910 source rows, 1 subtotal/total row | ☐ | ☐ |
| 83 · Ledger Final Account Statement F/A | October period, populated final account | 148 source rows, 22 subtotal/total rows | ☐ | ☐ |
| 86 · Recurring Deposit Outstanding F/A | October period | 2 RDs. Opening principal 10,000 + receipts 10,000 = closing 20,000. Interest 60 + 356 − 25 = 391. | ☐ | ☐ |
| 113 · Staff Sundry Debtor Outstanding | October period | 1 staff debtor, 2 source rows. Opening 1,400 + payments 300 − receipts 215 = closing 1,485. | ☐ | ☐ |
| 114 · Staff Sundry Creditor Outstanding | October period | 1 staff creditor, 2 source rows. Opening 3,100 + receipts 520 − payments 405 = closing 3,215. | ☐ | ☐ |
| 115 · Loan Outstanding for F/A HL | October period | 546 source rows, 3 subtotal/total rows | ☐ | ☐ |
| 150 · Interest Paid and Payable on Fixed Deposit | 1 Jan 2014–31 Dec 2021 | 10 source rows, 1 subtotal/total row | ☐ | ☐ |

### Jewel loan

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 99 · Jewel Loan Verification List | 30 October balance | 3 outstanding loans. 9 ornaments, gross 709 g, net 700 g and principal 1,000,000. Redeemed loan excluded. | ☐ | ☐ |
| 100 · Jewel Loan Stock Register | October period, jewel stock | 1 source row (stock summary only) with the original empty stock selection. With populated loans, reconcile opening + issues − redemptions to closing stock. | ☐ | ☐ |
| 101 · Jewel Loan Outstanding | 30 October balance | 3 outstanding loans. Disbursed 1,050,000, principal outstanding 1,000,000 and net weight 700 g. | ☐ | ☐ |
| 102 · Jewel Loan Overdue | 30 October balance | 1 overdue loan. Principal 600,000 in the first ageing bucket. Current and fully repaid loans excluded. | ☐ | ☐ |
| 103 · Jewel Loan Above Maximum Limit | 30 Oct, maximum ₹800,000. Repeat 31 Oct. | 2 loans for 1 member above the 800,000 limit. Total principal 900,000 as of 30 October, before the 31 October closure. | ☐ | ☐ |
| 105 · Jewel Loan Issue Register | October period | 2 October issues. Sanctioned 400,000, gross weight 606 g, net 600 g. September issues excluded. | ☐ | ☐ |
| 106 · Jewel Loan Redemption | October period | 2 collections. 1 full redemption of 140,000 and 1 partial repayment of 50,000. Principal collected 190,000. | ☐ | ☐ |
| 137 · Jewel Loan Claim | October period | 2 disbursements with ornament descriptions. Detail, grand total and amount in words agree at 400,000. | ☐ | ☐ |

### Dividend

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 56 · Dividend Calculation work sheet | Dividend calculation period 1 Apr 2025–31 Mar 2026 | 1,798 source rows, 813 subtotal/total rows | ☐ | ☐ |
| 97 · Dividend Pending List | 30 October balance | 1,299 source rows, 11 subtotal/total row | ☐ | ☐ |
| 124 · Dividend Paid Statement | 1 Apr 2025–30 Oct 2026 | 813 source rows, 814 subtotal/total rows | ☐ | ☐ |
| 128 · Dividend Pending List Mem-wise & Year-wise | 30 October balance | 1,299 source rows, 909 subtotal/total rows | ☐ | ☐ |
| 146 · Dividend Payment List | April 2026, posted dividend payment voucher | 1 source row, 2 subtotal/total rows | ☐ | ☐ |

### Staff

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 66 · Pay Bill | Same employee and posted September 2026 pay period | 4 source rows | ☐ | ☐ |
| 67 · Pay Bill Office Note | Same employee and posted September 2026 pay period | 4 source rows | ☐ | ☐ |
| 87 · Employee Provided Fund Register | Employee with PF or payroll history, 30 Sep 2025–30 Sep 2026 | 17 source rows, 1 subtotal/total row | ☐ | ☐ |
| 131 · Salary for the Year | Employee with PF or payroll history, 30 Sep 2025–30 Sep 2026 | 29 source rows, 2 subtotal/total rows | ☐ | ☐ |

### Loan

Select **Thrift & Credit Society Loans** unless the row specifies **Fixed Deposit Loans** or **Staff Loans**. On this branch the jewel options 68–70 appear under **Fixed Deposit Loans**.

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 15 · Loan Sanction Office Note | October, one posted sanction | 6 source rows, 1 subtotal/total row | ☐ | ☐ |
| 16 · Loan Ledger | October, enter member number and select one loan with ledger entries | 2 source rows, 1 subtotal/total row | ☐ | ☐ |
| 18 · Loan Outstanding Scheme-wise- Loan No-wise | 30 October balance | 533 source rows, 3 subtotal/total rows | ☐ | ☐ |
| 19 · Loan Outstanding Member-wise | 30 October balance | 533 source rows, 437 subtotal/total rows | ☐ | ☐ |
| 20 · Loan Overdue List Scheme-wise- Loan No-wise | 30 October balance | 63 source rows, 3 subtotal/total rows | ☐ | ☐ |
| 68 · JL Member wise Outstanding | Fixed Deposit Loans, 30 October | 2 members with 3 outstanding loans. Member balances 900,000 and 100,000 sum to 1,000,000. | ☐ | N/A |
| 69 · Jewel Loan verification statement with ornaments | Fixed Deposit Loans, 30 October | 3 outstanding loans with ornament descriptions. 9 pieces, net 700 g, assessed value 4,900,000 and principal 1,000,000. | ☐ | ☐ |
| 70 · Member wise JL OS More than 8 Lakhs | Fixed Deposit Loans, 30 October | 1 qualifying member with 2 loans totalling 900,000. The member with 100,000 was excluded. | ☐ | N/A |
| 107 · Demand Collection And Balance | October period | 531 source rows, 3 subtotal/total rows | ☐ | ☐ |
| 108 · Loan Reimbursement Application (TSIS) | Select a scheme and one eligible member, gross ₹50,000 and net ₹40,000 | 1 source row, 1 subtotal/total row | ☐ | ☐ |
| 132 · Loan Outstanding Factory-Wise and Active Members | 30 October balance | 431 source rows | ☐ | N/A |
| 141 · Loan Disbursement (HSIS) | October period | 14 source rows, 2 subtotal/total rows | ☐ | ☐ |
| 157 · Staff Loan Outstanding | Staff loan, 30 October | 2 source rows, 3 subtotal/total rows | ☐ | ☐ |

### Loan repayment schedule

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 126 · Equated monthly instalment | ₹100,000 at 8.5%, 120 months | 120 rows. First payment ₹1,240, last ₹1,213. Interest ₹48,773 and closing zero. | ☐ | ☐ |
| 126 · Equal monthly instalment | ₹120,000 at 0%, 24 months | 24 payments of ₹5,000. Interest zero, principal ₹120,000 and closing zero. | ☐ | ☐ |

### ECS demand

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| 22 · Demand vertical | Posted demand due 1 Nov 2026, same pay offices | 3,465 displayed rows | ☐ | N/A |
| 23 · Demand horizontal | Posted demand due 1 Nov 2026, same pay offices | 734 displayed rows | ☐ | N/A |
| 24 · Demand member-wise abstract | Posted demand due 1 Nov 2026, same pay offices | 740 displayed rows | ☐ | N/A |
| 25 · Demand ledger-wise abstract | Posted demand due 1 Nov 2026, same pay offices | 5 displayed rows | ☐ | N/A |
| 26 · Demand list for recovery | Posted demand due 1 Nov 2026, same pay offices | 734 displayed rows | ☐ | N/A |
| 27 · Stop demand | Due date 1 Jul 2016 | 12 displayed rows | ☐ | N/A |

### Account transaction explorer

| ID and option | Inputs | Expected result | Browser | Windows RDLC |
| --- | --- | --- | --- | --- |
| — · Account groups | FY opening through 30 Oct 2026 | 22 displayed rows | ☐ | N/A |
| — · Ledger balances | Continue the same populated drill-down path | 2 displayed rows | ☐ | N/A |
| — · Monthly activity | Continue the same populated drill-down path | 7 displayed rows | ☐ | N/A |
| — · Daily activity | Continue the same populated drill-down path | 4 displayed rows | ☐ | N/A |
| — · Vouchers | Continue the same populated drill-down path | 4 displayed rows | ☐ | N/A |
| — · Voucher detail | Continue the same populated drill-down path | 4 displayed rows | ☐ | N/A |

## Run log and sign-off

| Report, action and evidence ref. | Selected dates, IDs and filters | Expected → actual, page or cell | Result, tester and date | Issue or retest reference |
| --- | --- | --- | --- | --- |
| | | | | |

Record separate results when one format passes and the other fails. For a discrepancy, retain the relevant page from each output, the workbook row or cell, and the input selection. On preprinted stationery also retain the measured offset and printer settings.

- [ ] Browser reviewer __________ Date __________ · 95 paired selections and all 13 menu entries accounted for.
- [ ] Mac mini M4 print reviewer __________ Date __________ · Physical sheets and printer settings recorded.
- [ ] Windows reviewer __________ Date __________ · 79 RDLC comparisons accounted for and the 16 alternative references checked.
- [ ] Outstanding failures, blocked cases and retest owners __________

# PDF and Excel exports for reports under menu 11005007

Update the PCARDB and ECS application so staff can print a PDF and download an Excel workbook (`.xlsx`) for every report available under `menu_id 11005007`. Staff use a Mac mini M4 where the existing RDLC reports do not render. Preserve all RDLC files and existing RDLC printing options. The PDF and Excel exports must work independently of the RDLC renderer.

## Menu entries in scope

| Entry | `form_name` |
| ---: | --- |
| 1 | `report-accounts` |
| 2 | `report-member` |
| 3 | `report-termdeposit` |
| 4 | `report-audit` |
| 5 | `report-termdeposit` |
| 6 | `report-jewelloan` |
| 7 | `report-termdeposit` |
| 8 | `report-gb` |
| 9 | `report-staff` |
| 10 | `reports-loan` |
| 11 | `utility-emi-schedule` |
| 12 | `reports-demand` |
| 13 | `account-transaction-explorer` |

The menu lists `report-termdeposit` three times. Check each entry’s menu caption, parameters, and available report options before deciding which export logic they can share. Include every report selectable within each page.

## Implementation requirements

1. Inventory the reports exposed by each menu entry. Identify the RDLC definition, existing PDF support, and existing Excel support for each report.
2. Reuse working PDF exports and add PDF generation wherever it is missing. Use the corresponding RDLC as the reference for report headings, columns, grouping, subtotals, grand totals, and print layout. Ensure long reports print across pages with readable headings and no clipped columns.
3. Provide a **Print PDF** action and a **Download Excel** action for each report, following the application’s existing report controls. Both actions must use the report option and filters currently selected by the user.
4. Generate both formats from the same report data and calculation rules. Preserve branch scope, applicable date or financial-year filters, row ordering, and totals. For the transaction explorer, export the full filtered result across all pages. For the EMI schedule, export the schedule calculated from the entered terms.
5. Make Excel workbooks usable for reconciliation. Store amounts and dates as native Excel values and preserve identifiers with leading zeros as text.

## Verification and handover

Build `Infin8.Coapp.sln` and verify exports from the report pages using a development database. For each report, open the PDF and workbook generated with identical filters. Compare the detail rows, subtotals, and grand totals against the source report. Check PDF printing on the Mac mini M4, including at least one multi-page report.

Provide a coverage table by menu entry and report option showing PDF and Excel availability and verification results. Identify any checks still pending because the required device or representative data was unavailable.


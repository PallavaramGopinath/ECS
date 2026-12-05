using System.Collections;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Reporting;
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.UI.Controllers;

[Route("api/[controller]"), ApiController, Authorize(Roles = "Admin,Maker,Checker"), ReportExport]
public class ReportsAuditController(ReportOutput output, IReportsHandler reports, IGeneralHandler general,
    IReportsFinalAccountsHandler accounts, IWebHostEnvironment environment) : ControllerBase
{
    [HttpPost("print-audit-memtrn")]
    public Task<IActionResult> Members(rptReportAuditObject r) => Print(r, 71, 72, 73, 113, 114);

    [HttpPost("print-audit-jewelloan")]
    public Task<IActionResult> Loans(rptReportAuditObject r) => Print(r, 75, 76, 77, 78, 115);

    [HttpPost("print-audit-termdeposit")]
    public Task<IActionResult> Deposits(rptReportAuditObject r) => Print(r, 79, 86);

    [HttpPost("print-audit-ledger")]
    public Task<IActionResult> Ledger(rptReportAuditObject r) => Print(r, 83);

    [HttpGet("print-audit-dividend/{fromDate}/{toDate}/{reportId:int}/{brCode}")]
    public Task<IActionResult> Dividend(DateTime fromDate, DateTime toDate, int reportId, string brCode) =>
        Print(new() { FromDate = fromDate, ToDate = toDate, ReportId = reportId, BrCode = brCode }, 81);

    [HttpGet("print-audit-fd-interest/{fromDate}/{toDate}/{reportId:int}/{brCode}")]
    public Task<IActionResult> Interest(DateTime fromDate, DateTime toDate, int reportId, string brCode) =>
        Print(new() { FromDate = fromDate, ToDate = toDate, ReportId = reportId, BrCode = brCode }, 150);

    private async Task<IActionResult> Print(rptReportAuditObject r, params int[] allowed)
    {
        var user = this.GetUserInfoDto();
        var branch = user.BrCode;
        if (branch == null || branch != r.BrCode) return Forbid();
        if (!allowed.Contains(r.ReportId)) return BadRequest("Choose a report for this action.");
        var report = await reports.GetGroupReport(8, r.ReportId, branch);
        if (report == null) return NotFound();
        var from = r.FromDate.Date;
        var to = r.ToDate.Date;
        if (from == default || from > to || to == DateTime.MaxValue.Date)
            return BadRequest("Choose a valid reporting period.");
        var bank = await general.GetSocietyData(branch);
        var title = report.ReportName!.Trim();
        var period = $"From {from:dd-MM-yyyy} to {to:dd-MM-yyyy}";
        string dataset;
        IEnumerable data;
        switch (r.ReportId)
        {
            case 71 or 72 or 73 or 113 or 114:
                int type = r.ReportId switch { 71 => 3, 72 => 1, 73 => 2, 113 => 5, _ => 6 };
                dataset = "Ds_ScheduleMemberTrn";
                data = await accounts.GetRptMemberTrnSchedule(from, to, type, branch);
                break;
            case 75 or 76 or 77 or 78 or 115:
                int loanType = r.ReportId == 115 ? (bank.Bank_Type == 2 ? 6 : 1) : r.ReportId - 73;
                dataset = "Ds_FALoanOutstanding";
                data = await accounts.GetLoanOutstandingForFA_HL(from, to, loanType, branch);
                break;
            case 79 or 86:
                dataset = "Ds_TermDepositOutstanding";
                data = await accounts.GetTermDepositOutstandingFA(from, to, r.ReportId == 79 ? "F" : "R", branch);
                break;
            case 81:
                dataset = "Ds_FADividend";
                data = await accounts.GetDividendFA(from, to, 3, branch);
                break;
            case 83:
                if (r.FnlId is < 0 or > 5 || from < user.YrBeginningDate.Date || to > user.YrEndDate.Date)
                    return BadRequest("Select an account class and a period within the selected financial year.");
                string[] classes = ["Cash ledger", "Assets", "Liabilities", "Income", "Expenditure", "All ledgers"];
                period = $"{classes[r.FnlId]} · {period}";
                dataset = "Ds_FALedgerTrn";
                data = await accounts.GetLedgerOutstandingFA(from, to, user.YrId, r.FnlId, branch);
                break;
            default:
                dataset = "Ds_IntPaidPayableOnFD";
                data = await accounts.GetFDInterestPaidAndPayable(from, to, branch);
                break;
        }
        var path = Path.Combine(environment.ContentRootPath, "Reports", output.Layout(r.ReportId, title, report.ReportFileName));
        var parameters = new[] { new ReportParameter("paramSocietyName", bank.Bank_Name),
            new ReportParameter("paramReportHeader", $"{title} · {period}") };
        var source = new ReportDataSource(dataset, data);
        var statement = new AuditStatement(output.Format ?? "pdf", bank.Bank_Name!, ReportsMemberController.SocietyAddress(bank), title, period, branch);
        var bytes = output.Format == null ? output.Render(path, parameters, source) :
            data switch {
                List<rptMemberTrn> members => statement.Members(members, r.ReportId is 72 or 113),
                List<rptFALoanOutstanding> loans => statement.Loans(loans, r.ReportId == 115),
                List<rptTermDepositOutstanding> deposits => statement.Deposits(deposits),
                List<rptFADividend> dividends => statement.Dividend(dividends),
                List<rptFALedgerTrn> ledgers => statement.Ledger(ledgers),
                List<rptFAFDIntPaidPayable> interest => statement.Interest(interest),
                _ => throw new InvalidOperationException("Unsupported audit dataset.")
            };
        return File(bytes, output.Format == "xlsx" ? SingleSheetWorkbook.ContentType : "application/pdf", $"{title}.{output.Format ?? "pdf"}");
    }
}

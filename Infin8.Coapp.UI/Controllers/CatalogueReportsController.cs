using System.Collections;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Reporting;
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.UI.Controllers;

[ApiController, Authorize(Roles = "Admin,Maker,Checker"), Route("api/catalogue-reports")]
public sealed class CatalogueReportsController(CatalogueReportHandler catalogue, IReportsHandler reports,
    IEcsLoanSanctionHandler sanctions, IReportsLoanHandler loans, IReportsJewelLoanHandler jewels,
    IGeneralHandler general, ReportOutput output, IWebHostEnvironment environment) : ControllerBase
{
    [HttpGet("choices/{id:int}")]
    public Task<List<DropdownItem>> Choices(int id, DateTime from, DateTime to, int loanType) =>
        catalogue.Choices(id, from, to, loanType, this.GetUserInfoDto().BrCode!);

    [HttpPost]
    public async Task<IActionResult> Print(CatalogueReportRequest request, [FromQuery] string? export)
    {
        if (export is not (null or "pdf" or "xlsx")) return BadRequest();
        if (request.ReportId is not (12 or 13 or 15 or 18 or 20 or 68 or 69 or 70 or 107 or 108 or 132 or 146)) return BadRequest();
        var branch = this.GetUserInfoDto().BrCode!;
        var report = await reports.GetReportNameWithSignature(request.ReportId);
        if (report.BrCode?.Trim() != branch || report.ReportDelete) return NotFound();
        var society = await general.GetSocietyName(branch);
        var title = report.ReportName?.Trim() ?? "Report";
        var asOf = $"{title} as on {request.To:dd-MM-yyyy}";
        output.Title = title;
        output.Format = export;
        var parameters = new List<ReportParameter> { new("paramSocietyName", society), new("paramReportHeader", asOf) };
        IActionResult Download(byte[] bytes) => File(bytes, export == "xlsx" ? SingleSheetWorkbook.ContentType : "application/pdf",
            title + (export == "xlsx" ? ".xlsx" : ".pdf"));
        IActionResult Render(string layout, string dataset, IEnumerable data) => Download(output.Render(
            Path.Combine(environment.ContentRootPath, "Reports", layout), parameters, new ReportDataSource(dataset, data)));
        static SheetRow Row(bool bold, params object?[] values) => new(values.Select(v => new SheetCell(v)).ToList(), Emphasis: bold);
        List<SheetRow> rows = [];
        switch (request.ReportId)
        {
            case 12:
                var pending = await catalogue.Pending(request.To, branch);
                rows.Add(Row(true, "Member no.", "Member", "Period", "Dividend", "Thrift interest", "Total") with { Header = true });
                foreach (var d in pending) rows.Add(Row(false, d.MemberNo, d.MemberName, d.Period, d.Dividend, d.Interest, d.Dividend + d.Interest));
                rows.Add(Row(true, "Total", null, null, pending.Sum(d => d.Dividend), pending.Sum(d => d.Interest), pending.Sum(d => d.Dividend + d.Interest)));
                return Download(output.WriteTable([society, asOf], [1, 2, 2, 1, 1, 1], rows));
            case 13:
                if (request.SelectionId <= 0) return BadRequest("Select a fund-sharing period.");
                var period = (await catalogue.Choices(13, request.From, request.To, 0, branch)).SingleOrDefault(p => p.Value == request.SelectionId.ToString());
                if (period == null) return BadRequest("Select a fund-sharing period.");
                parameters[1] = new("paramReportHeader", $"{title} · {period.Text}");
                return Render("FWDFWS.rdlc", "Ds_FWDFWS", await catalogue.Sharing(request.SelectionId, branch));
            case 15:
                var note = await sanctions.GetOfficeNoteAsync(request.SelectionId, branch);
                if (note == null) return BadRequest("Select a sanction.");
                parameters[1] = new("paramReportHeader", note.ReportHeader);
                parameters.AddRange([new("paramNotes", note.Notes), new("ParamFirstSignature", note.FirstSignature),
                    new("ParamSecondSignature", note.SecondSignature), new("ParamThirdSignature", note.ThirdSignature)]);
                return Render("OfficeNote.rdlc", "Ds_OfficeNote", note.Lines);
            case 18: case 20:
                return Render("LoanOutstanding.rdlc", "Ds_LoanOutstanding", await catalogue.Outstanding(request, branch));
            case 68: case 70:
                var members = (await jewels.GetJewelLoanOutstandingList(request.To, branch)).GroupBy(j => new { j.MemberNo, j.PerNo, j.MemberName })
                    .Select(g => new { g.Key, Amount = g.Sum(l => l.Loan_OS) })
                    .Where(m => request.ReportId == 68 || m.Amount > 800000).OrderBy(m => m.Key.MemberNo).ToList();
                rows.Add(Row(true, "Member no.", "Personal no.", "Name", "Jewel loan outstanding") with { Header = true });
                foreach (var m in members) rows.Add(Row(false, m.Key.MemberNo, m.Key.PerNo, m.Key.MemberName, m.Amount));
                rows.Add(Row(true, "Total", null, null, members.Sum(m => m.Amount)));
                return Download(output.WriteTable([society, asOf], [1, 1, 2, 1.5], rows));
            case 69:
                var ornaments = await jewels.GetJewelLoanVerificationList(request.To, branch);
                return Download(output.Render(Path.Combine(environment.ContentRootPath, "Reports", "JewelLoan_Verification.rdlc"),
                    parameters, new ReportDataSource("Ds_JLVerification", ornaments), ReportsJLController.VerificationTotals(ornaments.ToList())));
            case 107:
                parameters[1] = new("paramReportHeader", $"{title} from {request.From:dd-MM-yyyy} to {request.To:dd-MM-yyyy}");
                return Render("LoanDCB.rdlc", "Ds_LoanDCB", await loans.GetLoanDCB(request.From, request.To, branch, request.LoanType));
            case 108:
                if (request.SelectionId <= 0 || request.Applicants.Count == 0 ||
                    request.Applicants.Any(a => string.IsNullOrWhiteSpace(a.MemberNo) || a.NetPay < 0 || a.GrossPay < a.NetPay)
                    || request.Applicants.Select(a => a.MemberNo.Trim()).Distinct().Count() != request.Applicants.Count)
                    return BadRequest("Select a scheme and enter a unique member number and valid pay for every applicant.");
                return Render("LoanReimbursementApplication.rdlc", "Ds_reimbApplication", await catalogue.Applications(request, branch));
            case 132:
                var balances = await catalogue.FactoryBalances(request, branch);
                rows.Add(Row(true, "Factory", "Member no.", "Personal no.", "Name", "Loan outstanding") with { Header = true });
                foreach (var office in balances.GroupBy(b => b.ReferName))
                {
                    foreach (var b in office) rows.Add(Row(false, b.ReferName, b.MemberNo, b.PerNo, b.MemberName, b.Loan_OS));
                    rows.Add(Row(true, office.Key + " total", null, null, null, office.Sum(b => b.Loan_OS)));
                }
                rows.Add(Row(true, "Grand total", null, null, null, balances.Sum(b => b.Loan_OS)));
                return Download(output.WriteTable([society, asOf], [2, 1, 1, 2, 1.5], rows));
            default:
                if (request.SelectionId <= 0) return BadRequest("Select a dividend payment voucher.");
                parameters[1] = new("paramReportHeader", $"{title} · voucher {request.SelectionId}");
                return Render("DividendPaymentList.rdlc", "Ds_DividendPaymentList", await reports.GetDividendPaymentListAsync(request.SelectionId, branch));
        }
    }
}

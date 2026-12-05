using System.Collections;
using Infin8.Coapp.Models;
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
    [HttpGet("loan-options")]
    public Task<List<Reports_Master>> LoanOptions() => reports.GetLoanReportCatalogue(this.GetUserInfoDto().BrCode!);

    [HttpGet("choices/{id:int}")]
    public Task<List<DropdownItem>> Choices(int id, DateTime from, DateTime to, int loanType) =>
        catalogue.Choices(id, from, to, loanType, this.GetUserInfoDto().BrCode!);

    [HttpPost]
    public async Task<IActionResult> Print(CatalogueReportRequest request, [FromQuery] string? export)
    {
        if (export is not (null or "pdf" or "xlsx")) return BadRequest();
        var id = request.ReportId;
        var group = id switch {
            12 or 13 => 1, 146 => 5,
            15 or 16 or 17 or 18 or 19 or 20 or 21 or 107 or 108 or 132 or 133 or 134 or 141 => 2,
            68 or 69 or 70 => 7, 157 => 16, _ => 0
        };
        if (group == 0) return BadRequest();
        var branch = this.GetUserInfoDto().BrCode!;
        var report = await reports.GetGroupReport(group, id, branch);
        if (report == null) return NotFound();
        var loanReport = group is 2 or 7 or 16;
        if (loanReport && request.LoanType != (group == 2 ? 1 : group == 7 ? 3 : 5))
            return BadRequest("Choose the loan type for this report.");
        bool hasPeriod = id is 15 or 16 or 17 or 21 or 107 or 141;
        if (loanReport && (request.To == default || request.To.Date == DateTime.MaxValue.Date || (hasPeriod && (request.From == default || request.From > request.To))))
            return BadRequest("Select a valid reporting date or period.");
        if (export == null && id is 17 or 21 or 132 or 133 or 134)
            return BadRequest("Choose Print PDF or Download Excel for this report.");
        var bank = await general.GetSocietyData(branch);
        var society = bank.Bank_Name ?? "";
        var title = id switch { 17 => "Loan Disbursement Register", 133 => "Loan Outstanding by Factory — Active Members",
            134 => "Loan Outstanding by Scheme — Active Members", _ => report.ReportName?.Trim() ?? "Report" };
        var dateLabel = hasPeriod ? $"For the period {request.From:dd-MM-yyyy} to {request.To:dd-MM-yyyy}" : $"As on {request.To:dd-MM-yyyy}";
        var asOf = $"{title} as on {request.To:dd-MM-yyyy}";
        output.Title = title;
        output.Format = export;
        if (id is 15 or 21 or 108 or 133 or 134)
        {
            var choices = await catalogue.Choices(id, request.From, request.To, request.LoanType, branch);
            var choice = choices.Find(c => decimal.TryParse(c.Value, out var key) && key == request.SelectionId);
            if (choice == null) return BadRequest(id == 15 ? "Select a sanction for this period." : id == 133 ? "Select a factory." : "Select a loan scheme.");
            if (id != 15) dateLabel += $" · {choice.Text}";
        }
        if (loanReport && export != null)
            output.SetLoanStatement(society, ReportsMemberController.SocietyAddress(bank), title, dateLabel, branch);
        var parameters = new List<ReportParameter> { new("paramSocietyName", society), new("paramReportHeader", hasPeriod ? $"{title} {dateLabel}" : asOf) };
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
                note.FirstSignature = report.FirstSignature;
                note.SecondSignature = report.SecondSignature;
                note.ThirdSignature = report.ThirdSignature;
                if (export != null)
                {
                    output.SetLoanStatement(society, ReportsMemberController.SocietyAddress(bank), note.ReportHeader ?? title,
                        $"Sanction dated {note.Lines[0].SanctionDate:dd-MM-yyyy}", branch);
                    return Download(LoanRegisterTables.OfficeNote(output, note));
                }
                parameters[1] = new("paramReportHeader", note.ReportHeader);
                parameters.AddRange([new("paramNotes", note.Notes), new("ParamFirstSignature", note.FirstSignature),
                    new("ParamSecondSignature", note.SecondSignature), new("ParamThirdSignature", note.ThirdSignature)]);
                return Render("OfficeNote.rdlc", "Ds_OfficeNote", note.Lines);
            case 16:
                if (request.LoanIds.Count == 0) return BadRequest("Select at least one loan.");
                var ledger = await loans.GetLoanLedger(request.LoanIds, request.From, request.To, branch);
                return export != null ? Download(LoanRegisterTables.Ledger(output, ledger, request.From))
                    : Render(report.ReportFileName!.Trim(), "Ds_LoanLedger", ledger);
            case 17:
                return Download(LoanRegisterTables.Disbursements(output, await catalogue.DisbursementRegister(request, branch)));
            case 18: case 19: case 20:
                return Render(report.ReportFileName!.Trim(), "Ds_LoanOutstanding", await catalogue.Outstanding(request, branch));
            case 21:
                return Download(LoanRegisterTables.Reimbursements(output, await catalogue.ReimbursementStatement(request, branch)));
            case 141:
                parameters[1] = new("paramReportHeader", $"{title} {dateLabel}");
                return Render(report.ReportFileName!.Trim(), "Ds_LoanDisbursementHSIS", await loans.GetLoanDisbursement(request.From, request.To, request.LoanType, branch));
            case 157:
            case 68 or 69 when report.ReportFileName?.Trim().EndsWith(".rdlc", StringComparison.OrdinalIgnoreCase) == true:
                return Render(report.ReportFileName!.Trim(), "Ds_LoanOutstanding", await catalogue.OtherOutstanding(request, branch));
            case 68: case 70:
                if (export == null) return BadRequest("Choose Print PDF or Download Excel for this report.");
                var members = await catalogue.MemberJewelBalances(request.To, branch, request.ReportId == 70 ? 800000 : 0);
                rows.Add(Row(true, "Member no.", "Personal no.", "Name", "Jewel loan outstanding") with { Header = true });
                foreach (var member in members)
                    rows.Add(Row(false, member.MemberNo, member.PersonalNo, member.MemberName, member.Principal));
                rows.Add(Row(true, "Total", null, null, members.Sum(m => m.Principal)));
                return Download(output.WriteTable([society, asOf], [1, 1, 2, 1.5], rows));
            case 69:
                var ornaments = await jewels.GetJewelLoanVerificationList(request.To, branch);
                return Download(output.Render(Path.Combine(environment.ContentRootPath, "Reports", "JewelLoan_Verification.rdlc"),
                    parameters, new ReportDataSource("Ds_JLVerification", ornaments), ReportsJLController.VerificationTotals(ornaments.ToList())));
            case 107:
                parameters[1] = new("paramReportHeader", $"{title} from {request.From:dd-MM-yyyy} to {request.To:dd-MM-yyyy}");
                var dcb = await loans.GetLoanDCB(request.From, request.To, branch, request.LoanType);
                return export != null ? Download(LoanRegisterTables.DemandCollectionBalance(output, dcb)) : Render("LoanDCB.rdlc", "Ds_LoanDCB", dcb);
            case 108:
                if (request.SelectionId <= 0 || request.Applicants.Count == 0 ||
                    request.Applicants.Any(a => string.IsNullOrWhiteSpace(a.MemberNo) || a.NetPay < 0 || a.GrossPay < a.NetPay)
                    || request.Applicants.Select(a => a.MemberNo.Trim()).Distinct().Count() != request.Applicants.Count)
                    return BadRequest("Select a scheme and enter a unique member number and valid pay for every applicant.");
                try { return Render("LoanReimbursementApplication.rdlc", "Ds_reimbApplication", await catalogue.Applications(request, branch)); }
                catch (ArgumentException e) { return BadRequest(e.Message); }
            case 132: case 133: case 134:
                var balances = await catalogue.FactoryBalances(request, branch);
                if (id != 132)
                {
                    rows.Add(Row(true, "Member no.", "Personal no.", "Member name", "Factory", "Scheme code", "Outstanding") with { Header = true });
                    foreach (var b in balances) rows.Add(Row(false, b.MemberNo, b.PerNo, b.MemberName, b.ReferName, b.Scheme_Id.ToString("00"), b.Loan_OS));
                    rows.Add(Row(true, "Total", null, null, null, null, balances.Sum(b => b.Loan_OS)));
                    return Download(output.WriteTable([society, asOf], [1, 1, 2.1, 1.5, 1, 1.3], rows));
                }
                rows.Add(Row(true, "Factory", "Member no.", "Personal no.", "Name", "Loan outstanding") with { Header = true });
                foreach (var office in balances.GroupBy(b => b.ReferName))
                {
                    foreach (var b in office) rows.Add(Row(false, b.ReferName, b.MemberNo, b.PerNo, b.MemberName, b.Loan_OS));
                    rows.Add(Row(true, office.Key + " total", null, null, null, office.Sum(b => b.Loan_OS)));
                }
                rows.Add(Row(true, "Grand total", null, null, null, balances.Sum(b => b.Loan_OS)));
                return Download(output.WriteTable([society, asOf], [2, 1, 1, 2, 1.5], rows));
            case 146:
                var vouchers = await catalogue.Choices(id, request.From, request.To, 0, branch);
                var voucher = vouchers.Find(v => v.Value == request.SelectionId.ToString());
                if (voucher == null) return BadRequest("Select a dividend payment voucher for this period.");
                var voucherLabel = $"Voucher {voucher.Text}";
                var payments = await reports.GetDividendPaymentListAsync(request.SelectionId, branch);
                if (export != null)
                    return Download(new DividendStatement(export, society, ReportsMemberController.SocietyAddress(bank),
                        title, voucherLabel, branch).PaymentVoucher(payments));
                parameters[1] = new("paramReportHeader", $"{title} · {voucherLabel}");
                return Render("DividendPaymentList.rdlc", "Ds_DividendPaymentList", payments);
            default:
                return BadRequest();
        }
    }
}

using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Reporting;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Utility.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.UI.Controllers;

[Route("api/[controller]"), ApiController, Authorize(Roles = "Admin,Maker,Checker")]
public class ReportsCertificateController(IReportsCertificateHandler handler, IReportsHandler reports, IGeneralHandler general,
    ReportOutput output, IWebHostEnvironment environment) : ControllerBase
{
    [HttpGet("MemberLoans/{memId:decimal}")]
    public Task<List<DropdownItem>> MemberLoans(decimal memId) =>
        handler.GetMemberLoansAsync(memId, this.GetUserInfoDto().BrCode!);

    [ReportExport, HttpPost("print")]
    public async Task<IActionResult> Print(rptReportCertificateObject request)
    {
        var branch = this.GetUserInfoDto().BrCode;
        if (string.IsNullOrWhiteSpace(branch) || (request.BrCode != null && request.BrCode != branch)) return Forbid();
        request.BrCode = branch;
        var report = await reports.GetGroupReport(15, request.ReportId, branch);
        if (report == null) return NotFound();
        if (request.MemId <= 0 || (request.ReportId == 117 && request.LoanId <= 0))
            return BadRequest("Choose a member and, for a loan certificate, their loan.");
        if (request.AsOnDate == default) return BadRequest("Choose a certificate date.");
        if (request.FromDate == default || request.ToDate.Date == DateTime.MaxValue.Date || request.FromDate.Date > request.ToDate.Date)
            return BadRequest("Choose a valid reporting period.");
        var bank = await general.GetSocietyData(branch);
        var data = await handler.BuildAsync(request);
        if (data.Message != null) return BadRequest(data.Message);
        var title = report.ReportName!.Trim();
        var file = output.Layout(request.ReportId, title, report.ReportFileName);
        var period = $"From {request.FromDate:dd-MM-yyyy} to {request.ToDate:dd-MM-yyyy}";
        byte[] bytes;
        if (output.Format is {} format)
        {
            var statement = new IncomeTaxStatement(format, bank.Bank_Name!, ReportsMemberController.SocietyAddress(bank), title, period, branch);
            bytes = statement.Certificate(data.Rows!, data.Content, report.ThirdSignature, request.AsOnDate);
        }
        else
        {
            var path = Path.Combine(environment.ContentRootPath, "Reports", file);
            var content = data.Content;
            if (data.Rows is rptCertificateLoan[] loans)
                content += $"\n\nPrincipal paid: Rs. {loans[0].PrlColl_Amt:N2}\nInterest paid: Rs. {loans[0].IntColl_Amt:N2}";
            ReportParameter[] parameters = [new("paramSocietyName", bank.Bank_Name), new("paramThirdSignature", report.ThirdSignature ?? ""),
                new("paramContent", content), new("paramAsOnDate", request.AsOnDate.ToString("dd-MM-yyyy"))];
            bytes = output.Render(path, parameters, data.DataSetName == null ? [] : [new ReportDataSource(data.DataSetName, data.Rows)]);
        }
        return File(bytes, output.Format == "xlsx" ? SingleSheetWorkbook.ContentType : "application/pdf", $"{title}.{output.Format ?? "pdf"}");
    }
}

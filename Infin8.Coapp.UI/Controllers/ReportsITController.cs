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
public class ReportsITController(IReportsITHandler handler, IReportsHandler reports, IGeneralHandler general,
    ReportOutput output, IWebHostEnvironment environment) : ControllerBase
{
    [ReportExport, HttpPost("print")]
    public async Task<IActionResult> Print(rptReportITObject request)
    {
        var branch = this.GetUserInfoDto().BrCode;
        if (string.IsNullOrWhiteSpace(branch) || (request.BrCode != null && request.BrCode != branch)) return Forbid();
        request.BrCode = branch;
        var report = await reports.GetGroupReport(14, request.ReportId, branch);
        if (report == null) return NotFound();
        if (request.ReportId == 111 && (request.AsOnDate == default || request.AsOnDate.Date == DateTime.MaxValue.Date))
            return BadRequest("Choose a valid as-on date.");
        if (request.ReportId != 111 && (request.FromDate == default || request.ToDate.Date == DateTime.MaxValue.Date || request.FromDate.Date > request.ToDate.Date))
            return BadRequest("Choose a valid reporting period.");
        var bank = await general.GetSocietyData(branch);
        var institution = bank.Bank_Type.ToInstitutionType();
        if (request.ReportId == 109 && !LoanCategoryPolicy.IsAllowed((LoanCategory)request.LoanType, institution))
            return BadRequest("Choose a loan type available to this society.");
        var data = await handler.BuildAsync(request);
        if (data.Message != null) return BadRequest(data.Message);
        var title = report.ReportName!.Trim();
        var file = output.Layout(request.ReportId, title, report.ReportFileName);
        var period = $"From {request.FromDate:dd-MM-yyyy} to {request.ToDate:dd-MM-yyyy}";
        if (request.ReportId == 111) period = $"As on {request.AsOnDate:dd-MM-yyyy}";
        if (request.ReportId == 109) period = $"{LoanCategoryPolicy.GetDisplayName(request.LoanType, institution)} · {period}";
        byte[] bytes;
        if (output.Format is {} format)
        {
            var statement = new IncomeTaxStatement(format, bank.Bank_Name!, ReportsMemberController.SocietyAddress(bank), title, period, branch);
            bytes = data.Rows switch
            {
                List<rptITLoan> rows => statement.Loans(rows),
                List<rptITShareCapital> rows => statement.Shares(rows),
                List<rptITMember> rows => statement.Members(rows),
                List<rptITFixedDeposit> rows => statement.Deposits(rows),
                _ => throw new InvalidOperationException("Unknown society tax report.")
            };
        }
        else
        {
            var path = Path.Combine(environment.ContentRootPath, "Reports", file);
            var parameters = data.Parameters.Select(p => new ReportParameter(p.Key, p.Value)).ToList();
            parameters.Add(new("paramSocietyName", bank.Bank_Name));
            bytes = output.Render(path, parameters, new ReportDataSource(data.DataSetName, data.Rows));
        }
        return File(bytes, output.Format == "xlsx" ? SingleSheetWorkbook.ContentType : "application/pdf", $"{title}.{output.Format ?? "pdf"}");
    }
}

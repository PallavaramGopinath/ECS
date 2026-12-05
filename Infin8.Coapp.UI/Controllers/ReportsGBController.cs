using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.BusinessLogic.Interface;
using Infin8.Coapp.Reporting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.UI.Controllers;

[Route("api/[controller]"), ApiController, ReportExport, Authorize(Roles = "Admin,Maker,Checker")]
public class ReportsGBController(ReportOutput output, IReportsHandler reports, IWebHostEnvironment environment,
    IReportsGBHandler dividends, IGeneralHandler general, IMemPayableMasterHandler periods) : ControllerBase
{
    [HttpGet("print-dividend-workingsheet/{reportId:int}/{pbleMasterId:decimal}/{brCode}")]
    public async Task<IActionResult> WorkingSheet(int reportId, decimal pbleMasterId, string brCode)
    {
        if (User.FindFirst("BrCode")?.Value != brCode) return Forbid();
        if (reportId != 56) return BadRequest("Choose the dividend calculation worksheet.");
        var period = (await periods.GetCalculatedDataList(1, "C", brCode)).Find(p => p.PbleMaster_Id == pbleMasterId);
        if (period == null) return BadRequest("Select a dividend calculation year.");
        var label = $"For the period {period.FromDate:dd-MM-yyyy} to {period.ToDate:dd-MM-yyyy} · Rate {period.ROI_Pble:0.##}%";
        return await Render(reportId, brCode, label, "Ds_DividendTDFWDWork",
            () => dividends.GetDividendWorkingSheet(pbleMasterId, brCode), (s, rows) => s.WorkingSheet(rows));
    }

    [HttpGet("print-dividnd-pendinglist/{reportId:int}/{asOnDate}/{brCode}")]
    public async Task<IActionResult> Pending(int reportId, DateTime asOnDate, string brCode)
    {
        if (User.FindFirst("BrCode")?.Value != brCode) return Forbid();
        if (reportId is not (97 or 128) || !ValidDate(asOnDate)) return BadRequest("Choose a pending list and an as-on date.");
        return await Render(reportId, brCode, $"As on {asOnDate:dd-MM-yyyy}", "Ds_DividendIntOnTDPending",
            () => dividends.GetDividendPendingList(asOnDate, brCode), (s, rows) => s.Pending(rows, reportId == 97));
    }

    [HttpGet("print-dividnd-paidlist/{reportId:int}/{fromDate}/{toDate}/{brCode}")]
    public async Task<IActionResult> Paid(int reportId, DateTime fromDate, DateTime toDate, string brCode)
    {
        if (User.FindFirst("BrCode")?.Value != brCode) return Forbid();
        if (reportId != 124 || !ValidDate(fromDate) || !ValidDate(toDate) || fromDate.Date > toDate.Date)
            return BadRequest("Select a valid dividend payment period.");
        return await Render(reportId, brCode, $"For the period {fromDate:dd-MM-yyyy} to {toDate:dd-MM-yyyy}", "Ds_DividendPaid",
            () => dividends.GetDividendPaidList(fromDate, toDate, brCode), (s, rows) => s.Paid(rows));
    }

    private static bool ValidDate(DateTime date) => date != default && date.Date < DateTime.MaxValue.Date;

    private async Task<IActionResult> Render<T>(int id, string branch, string period, string dataset,
        Func<Task<List<T>>> load, Func<DividendStatement, List<T>, byte[]> write)
    {
        var report = await reports.GetGroupReport(5, id, branch);
        if (report == null) return NotFound();
        var bank = await general.GetSocietyData(branch);
        var title = report.ReportName!.Trim();
        var layout = output.Layout(id, title, report.ReportFileName);
        var rows = await load();
        var society = bank.Bank_Name ?? "";
        if (output.Format is {} format)
        {
            var statement = new DividendStatement(format, society, ReportsMemberController.SocietyAddress(bank), title, period, branch);
            return File(write(statement, rows), format == "xlsx" ? Infin8.Coapp.Utility.SingleSheetWorkbook.ContentType : "application/pdf", $"{title}.{format}");
        }
        return File(output.Render(Path.Combine(environment.ContentRootPath, "Reports", layout),
            [new("paramSocietyName", society), new("paramReportHeader", $"{title} · {period}")],
            new ReportDataSource(dataset, rows)), "application/pdf");
    }
}

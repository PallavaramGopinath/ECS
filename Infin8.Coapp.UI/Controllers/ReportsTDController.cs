using System.Collections;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Reporting;
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.UI.Controllers;

[Route("api/[controller]"), ApiController, ReportExport, Authorize(Roles = "Admin,Maker,Checker")]
public class ReportsTDController(ReportOutput output, IWebHostEnvironment environment, IReportsHandler reports,
    IReportsTermDepositsHandler deposits, IGeneralHandler general) : ControllerBase
{
    [HttpGet("GetTDNos/{fromDate}/{toDate}/{tdSchemeType}/{brCode}")]
    [HttpGet("GetTDNosByMemId/{memId:decimal}/{fromDate}/{toDate}/{tdSchemeType}/{brCode}")]
    public async Task<ActionResult<List<DropdownItem>>> GetTDNos(DateTime fromDate, DateTime toDate, string tdSchemeType, string brCode, decimal? memId = null)
    {
        if (User.FindFirst("BrCode")?.Value != brCode) return Forbid();
        if (!ValidPeriod(fromDate, toDate) || tdSchemeType is not ("F" or "R")) return BadRequest("Choose a valid deposit type and date range.");
        return memId.HasValue ? await deposits.GetTDNos(memId.Value, tdSchemeType, fromDate, toDate, brCode)
                              : await deposits.GetTDNos(tdSchemeType, fromDate, toDate, brCode);
    }

    [HttpPost("print-termdeposit-register")]
    public Task<IActionResult> Register(rptReportTDObject request) => Print(request, 39, 40);

    [HttpPost("print-termdeposit-outstanding")]
    public Task<IActionResult> Outstanding(rptReportTDObject request) => Print(request, 41, 42, 51, 52);

    [HttpPost("print-termdeposit-outstanding-byMemId")]
    public Task<IActionResult> Individual(rptReportTDObject request) => Print(request, 123);

    [HttpPost("print-termdeposit-InterestPayable")]
    public Task<IActionResult> InterestPayable(rptReportTDObject request) => Print(request, 49);

    [HttpPost("print-termdeposit-maturityamount-payable")]
    public Task<IActionResult> MaturityPayable(rptReportTDObject request) => Print(request, 54, 122);

    [HttpPost("print-termdeposit-received-duringperiod")]
    public Task<IActionResult> Received(rptReportTDObject request) => Print(request, 120, 149);

    [HttpPost("print-termdeposit-refund-duringperiod")]
    public Task<IActionResult> Refunds(rptReportTDObject request) => Print(request, 148);

    private static bool ValidPeriod(DateTime start, DateTime to) =>
        start != default && to.Date < DateTime.MaxValue.Date && start.Date <= to.Date;

    private async Task<IActionResult> Print(rptReportTDObject r, params int[] allowed)
    {
        var id = r.ReportId;
        var branch = User.FindFirst("BrCode")?.Value;
        if (branch == null || branch != r.BrCode) return Forbid();
        if (!allowed.Contains(id)) return BadRequest("Choose a report for this action.");
        var report = await reports.GetGroupReport(4, id, branch);
        if (report == null) return NotFound();
        bool period = id is 39 or 40 or 120 or 148 or 149;
        if (period ? !ValidPeriod(r.FromDate, r.ToDate) : !ValidPeriod(r.AsOnDate, r.AsOnDate))
            return BadRequest("Choose a valid reporting date or period.");
        if (id is 39 or 40 && r.TDList?.Count is not > 0) return BadRequest("Select at least one deposit.");
        if (id == 123 && r.MemId <= 0) return BadRequest("Find a member before printing.");
        var bank = await general.GetSocietyData(branch);
        var title = report.ReportName!.Trim();
        var type = id is 39 or 51 or 52 or 54 ? "R" : "F";
        var dates = period ? $"For the period {r.FromDate:dd-MM-yyyy} to {r.ToDate:dd-MM-yyyy}" : $"As on {r.AsOnDate:dd-MM-yyyy}";
        var layout = output.Layout(id, title, report.ReportFileName);
        if (id == 54) layout = "TermDepositPayable.rdlc";
        var parameters = new List<ReportParameter> { new("paramSocietyName", bank.Bank_Name ?? "") };
        TermDepositStatement Statement() => new(output.Format!, bank.Bank_Name ?? "", ReportsMemberController.SocietyAddress(bank), title, dates, branch);
        byte[] Legacy(string dataset, IEnumerable rows) => output.Render(Path.Combine(environment.ContentRootPath, "Reports", layout),
            parameters, new ReportDataSource(dataset, rows));
        byte[] file;
        switch (id)
        {
            case 39 or 40:
                var register = await deposits.GetTermDepositRegister(r.TDList!, r.FromDate, r.ToDate, type, branch);
                file = output.Format != null ? Statement().Register(register, r.FromDate, type == "R", output.ReadPhoto) : Legacy("Ds_FixedDepositRegister", register);
                break;
            case 41 or 42 or 51 or 52 or 123:
                var balances = id == 123 ? await deposits.GetTermDepositOutstandingIndividual(r.MemId, r.AsOnDate, type, branch)
                                         : await deposits.GetTermDepositOutstanding(r.AsOnDate, type, branch);
                if (id == 123) dates += $" · Member {balances.FirstOrDefault()?.MemberNo ?? r.MemberNo}";
                parameters.Add(new("paramReportHeader", $"{title} · {dates}"));
                if (id is 41 or 51) balances = balances.OrderBy(d => d.MemberNo).ThenBy(d => d.TD_No).ToList();
                file = output.Format != null ? Statement().Outstanding(balances, id is 41 or 51) : Legacy("Ds_FixedDepositOutstanding", balances);
                break;
            case 49 or 54 or 122:
                var payable = id == 49 ? await deposits.GetTermDepositPayable(r.AsOnDate, type, branch)
                                       : await deposits.GetTermDepositMaturityPayable(r.AsOnDate, type, branch);
                parameters.Add(new("paramReportHeader", $"{title} · {dates}"));
                file = output.Format != null ? Statement().Payable(payable) : Legacy("Ds_TermDepositPayable", payable);
                break;
            case 120 or 149:
                var received = await deposits.GetTermDepositReceivedDuringPeriod(r.FromDate, r.ToDate, type, branch);
                parameters.Add(new("paramReportHeader", $"{title} · {dates}"));
                file = output.Format != null ? Statement().Received(received) : Legacy("Ds_NewTDBetweenDates", received);
                break;
            default:
                var refunds = await deposits.GetFDRefundBetweenDated(r.FromDate, r.ToDate, type, branch);
                parameters.Add(new("paramReportHeader", $"{title} · {dates}"));
                file = output.Format != null ? Statement().Refunds(refunds) : Legacy("Ds_TDRefundBetweenDates", refunds);
                break;
        }
        return File(file, output.Format == "xlsx" ? SingleSheetWorkbook.ContentType : "application/pdf");
    }
}

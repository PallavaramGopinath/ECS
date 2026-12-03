using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Reporting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.UI.Controllers;

[Route("api/[controller]")]
[ApiController, Authorize(Roles = "Admin,Maker,Checker"), ReportExport]
public class ReportsAccountController(ReportOutput output, IWebHostEnvironment environment,
    IReportsAccountHandler accounts, IGeneralHandler general, IReportsHandler reports) : ControllerBase
{
    [HttpPost("print-ledgerName")]
    public Task<IActionResult> Print_LedgerNameList(rptReportAccountObject request) => Render(request, 31);

    [HttpPost("print-chitta")]
    public Task<IActionResult> Print_Chtta(rptReportAccountObject request) => Render(request, 32);

    [HttpPost("print-daybook")]
    public Task<IActionResult> Print_DayBook(rptReportAccountObject request) => Render(request, 33);

    [HttpPost("print-generalLedger")]
    public Task<IActionResult> Print_GeneralLedger(rptReportAccountObject request) => Render(request, 34);

    [HttpPost("print-receiptAndCharges")]
    public Task<IActionResult> Print_ReceiptAndCharges(rptReportAccountObject request) => Render(request, 35);

    [HttpPost("print-balanceSheet")]
    public Task<IActionResult> Print_BalanceSheet(rptReportAccountObject request) =>
        output.Format is "pdf" or "xlsx" ? ComparativeSheet(request, download: true) : Render(request, 37);

    [HttpGet("balance-sheet/years")]
    [HttpGet("loss-and-profit/years")]
    public async Task<IActionResult> BalanceSheetYears()
    {
        var branch = User.FindFirst("BrCode")?.Value;
        if (string.IsNullOrEmpty(branch)) return Forbid();
        return Ok(await accounts.GetBalanceSheetYears(branch));
    }

    [HttpPost("balance-sheet/view")]
    public Task<IActionResult> ViewBalanceSheet(rptReportAccountObject request) =>
        ComparativeSheet(request, download: false);

    private async Task<IActionResult> ComparativeSheet(rptReportAccountObject request, bool download)
    {
        var branch = User.FindFirst("BrCode")?.Value;
        if (string.IsNullOrEmpty(branch) || request.BrCode != branch) return Forbid();
        if (request.ReportId != 37) return BadRequest("Select Balance Sheet.");
        if (await reports.GetAccountReport(37, branch) == null) return NotFound();
        var sheet = await accounts.GetComparativeBalanceSheet(branch, request);
        if (sheet == null) return BadRequest("Select an as-on date within the branch financial year.");
        sheet.Society = await general.GetSocietyName(branch);
        if (!download) return Ok(sheet);
        output.Title = $"Balance_Sheet_{branch}_{sheet.AsOn:yyyy-MM-dd}";
        var bytes = BalanceSheetExport.Write(output.Format!, sheet, User.Identity?.Name ?? "");
        return File(bytes, output.Format == "pdf" ? "application/pdf" : Infin8.Coapp.Utility.SingleSheetWorkbook.ContentType);
    }

    [HttpPost("loss-and-profit/statement")]
    public async Task<IActionResult> ProfitLoss(rptReportAccountObject request)
    {
        var branch = User.FindFirst("BrCode")?.Value;
        if (string.IsNullOrEmpty(branch) || request.BrCode != branch) return Forbid();
        if (request.ReportId != 38) return BadRequest("Select Loss and Profit Statement.");
        if (await reports.GetAccountReport(38, branch) == null) return NotFound();
        var statement = await accounts.GetProfitLossStatement(branch, request);
        if (statement == null) return BadRequest("Select a financial year for this branch.");
        statement.Society = await general.GetSocietyName(branch);
        if (output.Format is not ("pdf" or "xlsx")) return Ok(statement);
        output.Title = $"Profit_Loss_{branch}_{statement.Year.Start:yyyy}-{statement.Year.End:yy}";
        var bytes = ProfitLossExport.Write(output.Format, statement, User.Identity?.Name ?? "");
        return File(bytes, output.Format == "pdf" ? "application/pdf" : Infin8.Coapp.Utility.SingleSheetWorkbook.ContentType);
    }

    [HttpPost("print-lossAndProfit")]
    public Task<IActionResult> Print_LossAndProfit(rptReportAccountObject request) => Render(request, 38);

    private async Task<IActionResult> Render(rptReportAccountObject request, int reportId)
    {
        var branch = User.FindFirst("BrCode")?.Value;
        if (string.IsNullOrEmpty(branch) || branch != request.BrCode) return Forbid();
        if (request.ReportId != reportId) return BadRequest("Select the matching Accounts report.");
        var report = await reports.GetAccountReport(reportId, branch);
        if (report == null) return NotFound();

        var from = request.FromDate.Date;
        var to = request.ToDate.Date;
        var year = request.YrId;
        if (reportId != 31 && (from == default || to < from))
            return BadRequest("Select a valid reporting period.");
        var society = await general.GetSocietyName(branch);
        var parameters = new List<ReportParameter> { new("paramSocietyName", society) };
        if (reportId is 32 or 33 or 34)
        {
            parameters.Add(new("ParamFirstSignature", report.FirstSignature ?? ""));
            parameters.Add(new("ParamSecondSignature", report.SecondSignature ?? ""));
            parameters.Add(new("ParamThirdSignature", report.ThirdSignature ?? ""));
        }

        FileContentResult BookExport(byte[] bytes)
        {
            output.Title = report.ReportName;
            return File(bytes, output.Format == "pdf" ? "application/pdf" : Infin8.Coapp.Utility.SingleSheetWorkbook.ContentType);
        }

        ReportDataSource data;
        switch (reportId)
        {
            case 31:
                parameters.Add(new("paramReportHeader", report.ReportName));
                data = new("Ds_LedgerNameList", await accounts.GetLedgerNameList(branch));
                break;
            case 32:
                var chitta = await accounts.GetChittaBook(from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), year, branch);
                var receipts = chitta.Where(r => r.voc_rpt > 0).OrderBy(r => r.Voc_Date)
                    .ThenByDescending(r => r.voc_rpt_No is { Length: >= 3 } number ? number.Substring(1, 2) : r.voc_rpt_No)
                    .ThenBy(r => r.voc_Rpt_slNo);
                var payments = chitta.Where(r => r.voc_pmt > 0).OrderBy(r => r.Voc_Date).ThenBy(r => r.voc_pmt_No);
                var orderedChitta = receipts.Concat(payments).ToList();
                if (output.Format is "pdf" or "xlsx")
                    return BookExport(ChittaBookExport.Write(output.Format, society, from, to,
                        orderedChitta, report.FirstSignature, report.SecondSignature, report.ThirdSignature));
                data = new("Ds_ChittaBook", orderedChitta);
                break;
            case 33:
                var dayBook = await accounts.GetDayBook(from.ToString("yyyy-MM-dd"), to.ToString("yyyy-MM-dd"), year, branch);
                if (output.Format is "pdf" or "xlsx")
                    return BookExport(DayBookExport.Write(output.Format, society, branch, from, to, dayBook));
                data = new("Ds_DayBook", dayBook);
                break;
            case 34:
                if (request.LedgerList is not { Count: > 0 }) return BadRequest("Select at least one ledger.");
                parameters.Add(new("paramReportHeader", report.ReportName));
                var ledgerRows = await accounts.GetGeneralLedger(from, to, request.LedgerList, year, branch);
                if (output.Format is "pdf" or "xlsx")
                    return BookExport(GeneralLedgerExport.Write(output.Format, society, from, to,
                        ledgerRows, report.FirstSignature, report.SecondSignature, report.ThirdSignature));
                data = new("Ds_GeneralLedger", ledgerRows);
                break;
            case 35:
                parameters.Add(new("paramReportHeader", $"{report.ReportName} from {from:dd-MM-yyyy} to {to:dd-MM-yyyy}"));
                var receiptRows = await accounts.GetReceiptAndCharges(from, to, year, branch);
                if (output.Format is "pdf" or "xlsx")
                    return BookExport(ReceiptAndChargesExport.Write(output.Format, society, from, to, receiptRows));
                data = new("Ds_ReceiptAndCharges", receiptRows);
                break;
            case 37:
                parameters.Add(new("paramFromDate", from.ToString("yyyy-MM-dd")));
                parameters.Add(new("paramToDate", to.ToString("yyyy-MM-dd")));
                var balanceRows = await accounts.GetBalanceSheet(from, to, year, branch);
                data = new("Ds_BalanceSheet", balanceRows);
                break;
            case 38:
                parameters.Add(new("paramReportHeader", $"{report.ReportName} from {from:dd-MM-yyyy} to {to:dd-MM-yyyy}"));
                data = new("Ds_LossAndProfit", await accounts.GetLossAndProfit(from, to, year, branch));
                break;
            default:
                return NotFound();
        }

        var layout = output.Layout(reportId, report.ReportName, report.ReportFileName);
        var bytes = output.Render(Path.Combine(environment.ContentRootPath, "Reports", layout), parameters, data);
        return File(bytes, "application/pdf"); // ReportExport supplies the requested portable media type and filename.
    }
}

using Infin8.Coapp.Dto;
using Infin8.Coapp.Reporting;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.UI.Controllers;

[AttributeUsage(AttributeTargets.Method | AttributeTargets.Class)]
public sealed class ReportExportAttribute : ActionFilterAttribute
{
    public override async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var request = context.HttpContext.Request;
        if (!request.Query.TryGetValue("export", out var query)) { await next(); return; }
        var format = query.ToString();
        if (format is not ("pdf" or "xlsx")) { context.Result = new BadRequestResult(); return; }
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true) { context.Result = new UnauthorizedResult(); return; }
        if (!(user.IsInRole("Admin") || user.IsInRole("Maker") || user.IsInRole("Checker"))) { context.Result = new ForbidResult(); return; }
        var branch = user.FindFirst("BrCode")?.Value;
        var args = context.ActionArguments;
        var input = args.Values.FirstOrDefault(a => a?.GetType().Namespace == typeof(rptReportAccountObject).Namespace);
        var requestedBranch = input switch
        {
            rptReportAccountObject a => a.BrCode, rptReportAuditObject a => a.BrCode,
            rptReportEmployeeObject a => a.BrCode, rptReportTDObject a => a.BrCode,
            rptReportJewelObject a => a.BrCode, rptReportLoanObject a => a.BrCode,
            rptReportITObject tax => tax.BrCode ?? branch, rptReportCertificateObject certificate => certificate.BrCode ?? branch,
            rptReceiptObject a => a.brCode, rptReportEmiObject => branch,
            _ => args.TryGetValue("brCode", out var b) ? b as string : null
        };
        if (branch == null || requestedBranch != branch) { context.Result = new ForbidResult(); return; }

        var db = context.HttpContext.RequestServices.GetRequiredService<CSISContext>();
        // Some older report handlers query by primary key alone. Check the owning branch before calling them.
        bool permitted = input switch
        {
            rptReceiptObject { DepositId: {} deposit } => await db.TermDeposit_Master.AnyAsync(t => t.TD_Id == deposit && t.BrCode == branch),
            rptReceiptObject a => await db.Fin_Voucher.AnyAsync(v => v.Voc_Id == a.vocId && v.BrCode == branch),
            rptReportTDObject { ReportId: 39 or 40, TDList: {} ids } =>
                await db.TermDeposit_Master.CountAsync(t => ids.Contains(t.TD_Id) && t.BrCode == branch) == ids.Distinct().Count(),
            rptReportEmployeeObject a => (a.ReportId == 131 || await db.Emp_Master.AnyAsync(e => e.Mem_Id == a.Emp_Id && e.BrCode == branch))
                && (a.ReportId is not (66 or 67) || await db.Pay_Init.AnyAsync(p => p.Pay_Id == a.Pay_Id && p.BrCode == branch)),
            _ when args.TryGetValue("memId", out var id) && id is decimal member =>
                await db.mem_master.AnyAsync(m => m.mem_id == member && m.brcode == branch),
            _ => true
        };
        if (!permitted) { context.Result = new ForbidResult(); return; }

        var output = context.HttpContext.RequestServices.GetRequiredService<ReportOutput>();
        output.Format = format;
        var result = await next();
        if (result.Exception != null || result.Result is not (FileContentResult or ObjectResult)) return;
        var bytes = result.Result switch { FileContentResult file => file.FileContents, ObjectResult { Value: byte[] data } => data, _ => null };
        if (bytes == null) return;
        if (bytes.Length == 0) { result.Result = new UnprocessableEntityObjectResult("The report could not be generated for this selection."); return; }
        result.Result = new FileContentResult(bytes, format == "pdf" ? "application/pdf" : SingleSheetWorkbook.ContentType)
        { FileDownloadName = (output.Title ?? "Report") + "." + format };
    }
}

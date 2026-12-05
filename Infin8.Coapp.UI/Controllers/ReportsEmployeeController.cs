using System.Collections;
using Infin8.Coapp.Reporting;
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Reporting.NETCore;

namespace Infin8.Coapp.UI.Controllers;

[Route("api/[controller]"), ApiController, Authorize(Roles = "Admin,Maker,Checker")]
public class ReportsEmployeeController(ReportOutput output, IReportsHandler reports, IWebHostEnvironment environment,
    IReportsEmployeeHandler staff, IGeneralHandler general) : ControllerBase
{
    [HttpGet("employees")]
    public Task<List<DropdownItem>> Employees() => staff.Employees(this.GetUserInfoDto().BrCode!);

    [HttpGet("salary-months/{employee:decimal}")]
    public Task<List<DropdownItem>> SalaryMonths(decimal employee)
    {
        var user = this.GetUserInfoDto();
        return staff.SalaryMonths(employee, user.YrId, user.BrCode!);
    }

    [ReportExport, HttpPost("Print_PayBillOfficeNote")]
    public Task<IActionResult> PayBill(rptReportEmployeeObject r) => Print(r, 66, 67);
    [ReportExport, HttpPost("Print_PFRegister")]
    public Task<IActionResult> PFRegister(rptReportEmployeeObject r) => Print(r, 87);
    [ReportExport, HttpPost("Print_OneYearPayBill")]
    public Task<IActionResult> Salary(rptReportEmployeeObject r) => Print(r, 131);

    private async Task<IActionResult> Print(rptReportEmployeeObject r, params int[] allowed)
    {
        var user = this.GetUserInfoDto();
        var branch = user.BrCode;
        if (branch == null || branch != r.BrCode) return Forbid();
        if (!allowed.Contains(r.ReportId)) return BadRequest("Choose an employee report for this action.");
        var report = await reports.GetGroupReport(6, r.ReportId, branch);
        if (report == null) return NotFound();
        var monthly = r.ReportId is 66 or 67;
        if (!monthly && (r.FromDate == default || r.ToDate.Date == DateTime.MaxValue.Date || r.FromDate.Date > r.ToDate.Date))
            return BadRequest("Choose a valid reporting period.");
        var title = r.ReportId == 87 ? "Employee Provident Fund Register" : report.ReportName!.Trim();
        var period = $"From {r.FromDate:dd-MM-yyyy} to {r.ToDate:dd-MM-yyyy}";
        if (r.ReportId != 131)
        {
            var employee = (await staff.Employees(branch)).Find(e => e.Value == r.Emp_Id.ToString());
            if (employee == null) return BadRequest("Choose an employee in this branch.");
            period = $"{employee.Text} · {period}";
        }
        var bank = await general.GetSocietyData(branch);
        var society = bank.Bank_Name ?? "";
        var layout = output.Layout(r.ReportId, title, report.ReportFileName);
        var parameters = new List<ReportParameter> { new("paramSocietyName", society) };
        EmployeeStatement Statement() => new(output.Format!, society, ReportsMemberController.SocietyAddress(bank), title, period, branch);
        byte[] Legacy(string dataset, IEnumerable data)
        {
            parameters.Add(new("paramReportHeader", $"{title} · {period}"));
            return output.Render(Path.Combine(environment.ContentRootPath, "Reports", layout), parameters, new ReportDataSource(dataset, data));
        }
        byte[] bytes;
        if (monthly)
        {
            var month = (await staff.SalaryMonths(r.Emp_Id, user.YrId, branch)).Find(m => m.Value == r.Pay_Id.ToString());
            if (month == null) return BadRequest("Choose a salary month for this employee in the selected financial year.");
            period = month.Text!;
            var rows = await staff.GetEmpPayBill(r.Emp_Id, r.Pay_Id, branch, officeNote: r.ReportId == 67);
            if (rows.Count == 0) return BadRequest("No verified payslip for this selection.");
            bytes = output.Format != null ? Statement().PayBill(rows, r.ReportId == 67) : Legacy("Ds_EmpPayBill", rows);
        }
        else if (r.ReportId == 87)
        {
            var (rows, rates) = await staff.GetEmpPFLedger(r.Emp_Id, r.FromDate, r.ToDate, branch);
            parameters.Add(new("paramRoiList", rates));
            bytes = output.Format != null ? Statement().ProvidentFund(rows, rates) : Legacy("Ds_EmpPFRegister", rows);
        }
        else
        {
            var rows = await staff.GetEmployee12MonthsSalary(r.FromDate, r.ToDate, branch);
            bytes = output.Format != null ? Statement().Salary(rows) : Legacy("Ds_SalaryForTheYear", rows);
        }
        return File(bytes, output.Format == "xlsx" ? SingleSheetWorkbook.ContentType : "application/pdf", $"{title}.{output.Format ?? "pdf"}");
    }
}

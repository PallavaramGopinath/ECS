using Infin8.Coapp.Dto;
using Infin8.Coapp.Utility;

namespace Infin8.Coapp.Reporting;

public sealed class EmployeeStatement(string format, string society, string? address, string title, string period, string branch)
{
    private static SheetRow Row(params object?[] cells) => new(cells.Select(v => new SheetCell(v)).ToList());
    private static SheetRow Header(params string[] labels) => Row(labels) with { Header = true };
    private static SheetRow Band(string? label, int span) => new([new(label, span)], Emphasis: true);

    private byte[] Write(double[] widths, List<SheetRow> rows, List<int>? employeeBreaks = null)
    {
        var heading = MemberRegister.Heading.Create(society, address, title, period, branch, null, null, null);
        var table = new ReportTable([], widths, rows);
        if (employeeBreaks != null) table.PageBreaks.UnionWith(employeeBreaks);
        return StatementTableExport.Write(format, heading, table, "Employees", sectionHeaders: employeeBreaks != null, landscapePaper: true);
    }

    public byte[] PayBill(List<rptEmpPayBill> data, bool officeNote)
    {
        List<SheetRow> rows = [];
        if (data.Count > 0)
        {
            var s = data[0];
            rows.Add(Row("Employee", s.MemberName, "Designation", s.Emp_Desgn));
            rows.Add(Row("Date of joining", s.Doj, "Pay scale", s.Emp_Scale));
            rows.Add(Row("Date of birth", s.Dob, "Date of retirement", s.Dor));
            rows.Add(Header("Earnings", "Amount", "Deductions", "Amount"));
            foreach (var d in data)
                rows.Add(Row(d.All_Name, d.All_Name == null ? null : d.Allowance_Amt, d.Decution_Name,
                    d.Decution_Name == null ? null : d.Deduction_Amt));
            rows.Add(Row("Gross pay", s.Pay_Tot_Allowance, "Total deductions", s.Pay_Tot_Deductions) with { Emphasis = true });
            rows.Add(Row(officeNote ? "Society PF contribution" : null, officeNote ? s.Pay_PF : null,
                "Net pay", s.Pay_Net) with { Emphasis = true });
            if (officeNote)
                rows.Add(Row("Passed for payment", s.Pay_Tot_Allowance + s.Pay_PF, null, null) with { Emphasis = true });
            rows.Add(Band(s.RsInWords, 4));
            rows.Add(new([new("Secretary", 2), new("Signature of employee", 2)]));
        }
        return Write([2.1, 1.5, 2.1, 1.5], rows);
    }

    public byte[] ProvidentFund(List<rptEmpPF> data, string rates)
    {
        List<SheetRow> rows = [Header("Date", "Employee subscription incl. VPF", "Employee withdrawal", "Employee balance", "Days",
            "Employee product", "Employee interest", "Society contribution", "Society withdrawal", "Society balance",
            "Society product", "Society interest", "Total balance")];
        foreach (var d in data)
        {
            if (d.IsOpening)
                rows.Add(Row("Opening", null, null, d.Pf_Balance, null, null, null, null, null, d.Bpf_Balance, null, null,
                    d.Total_Balance) with { Emphasis = true });
            else
                rows.Add(Row(d.Pf_Date, d.Pf_Subscription, d.Pf_Withdrawn, d.Pf_Balance, d.No_Of_Days, d.Pf_Product,
                    d.Epf_Interest, d.Bpf_Contribution, d.Bpf_Withdrawn, d.Bpf_Balance, d.Bpf_Product, d.Bpf_Interest, d.Total_Balance));
        }
        if (data.LastOrDefault() is {} last)
        {
            rows.Add(Row("Totals / closing", data.Sum(r => r.Pf_Subscription), data.Sum(r => r.Pf_Withdrawn),
                last.Pf_Balance, null, null, data.Sum(r => r.Epf_Interest), data.Sum(r => r.Bpf_Contribution),
                data.Sum(r => r.Bpf_Withdrawn), last.Bpf_Balance, null, data.Sum(r => r.Bpf_Interest), last.Total_Balance) with { Emphasis = true });
            foreach (var rate in rates.Split('\n', StringSplitOptions.RemoveEmptyEntries)) rows.Add(Band(rate, 13));
        }
        return Write([1.17, 1, 1, 1.32, .5, 1.28, .95, 1, .95, 1.32, 1.28, .95, 1.4], rows);
    }

    public byte[] Salary(List<rptEmp12MonthsSalary> data)
    {
        var columns = Header("Salary month / payment", "Basic incl. grade & personal", "DA", "Other allowances", "Gross pay",
            "PF incl. VPF", "Other deductions", "Total deductions", "Net pay", "SLS", "Ex gratia", "Bonus");
        List<SheetRow> rows = [];
        List<int> employeeBreaks = [];
        foreach (var emp in data.GroupBy(d => d.Emp_Id))
        {
            var first = emp.First();
            employeeBreaks.Add(rows.Count);
            rows.Add(Band(string.Join(" · ", new[] { first.MemberName, first.Emp_Desgn }.Where(s => !string.IsNullOrWhiteSpace(s))), 12) with { Header = true });
            rows.Add(columns);
            foreach (var d in emp)
                rows.Add(Row(d.SalaryMonth, d.Pay_Basic_Earned + d.Pay_GradePay_Earned + d.Pay_PP_Earned, d.Pay_DA_Earned,
                    d.OtherAllowances, d.Pay_Tot_Allowance, d.Pay_PF + d.Pay_VPF, d.OtherDeductions, d.Pay_Tot_Deductions,
                    d.Pay_Net, d.Pay_SLS, d.Pay_Exgratia, d.Pay_Bonus));
            rows.Add(Totals("Employee total", emp));
        }
        if (data.Count > 0) rows.Add(Totals("Grand total", data));
        else rows.Add(columns);
        return Write([1.8, 1.2, 1.05, 1.05, 1.25, 1.05, 1.05, 1.1, 1.25, .95, .95, .95], rows, employeeBreaks);

        static SheetRow Totals(string label, IEnumerable<rptEmp12MonthsSalary> group) => Row(label,
            group.Sum(d => d.Pay_Basic_Earned + d.Pay_GradePay_Earned + d.Pay_PP_Earned), group.Sum(d => d.Pay_DA_Earned),
            group.Sum(d => d.OtherAllowances), group.Sum(d => d.Pay_Tot_Allowance), group.Sum(d => d.Pay_PF + d.Pay_VPF),
            group.Sum(d => d.OtherDeductions), group.Sum(d => d.Pay_Tot_Deductions), group.Sum(d => d.Pay_Net),
            group.Sum(d => d.Pay_SLS), group.Sum(d => d.Pay_Exgratia), group.Sum(d => d.Pay_Bonus)) with { Emphasis = true };
    }
}

using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Infin8.Coapp.Repository
{
    public class ReportsEmployeeRepository : Repository<Reports_Master>, IReportsEmployeeRepository
    {
        public CSISContext CSISContext => (CSISContext)Context;
        public ReportsEmployeeRepository(CSISContext context) : base(context)
        {
        }
        public Task<List<DropdownItem>> Employees(string branch) =>
            (from e in CSISContext.Emp_Master join m in CSISContext.mem_master on e.Mem_Id equals m.mem_id
             where e.BrCode == branch && m.brcode == branch && !e.Emp_Delete && !m.memberdelete
             orderby m.membername, m.memberno
             select new DropdownItem { Value = e.Mem_Id.ToString(), Text = m.membername + " · " + m.memberno }).ToListAsync();

        public async Task<List<DropdownItem>> SalaryMonths(decimal employee, decimal year, string branch)
        {
            var periods = await (from p in CSISContext.Pay_Init
                where p.BrCode == branch && p.Yr_Id == year && !p.Pay_Delete && p.Pay_Des == "P"
                    && CSISContext.Pay_Slip.Any(s => s.BrCode == branch && s.Pay_Id == p.Pay_Id && s.Mem_Id == employee
                        && !s.Pay_Delete && s.Voc_Status == "V")
                orderby p.Pay_Year descending, p.Pay_Month descending, p.Pay_Id descending
                select new { p.Pay_Id, p.Pay_Month, p.Pay_Year }).ToListAsync();
            return periods.Select(p => new DropdownItem { Value = p.Pay_Id.ToString(),
                Text = new DateTime(p.Pay_Year, p.Pay_Month, 1).ToString("MMMM yyyy") }).ToList();
        }

        public async Task<List<rptEmpPayBill>> GetEmpPayBill(decimal empId, decimal payId, string brCode)
        {
            var header = await (from s in CSISContext.Pay_Slip
                join p in CSISContext.Pay_Init on s.Pay_Id equals p.Pay_Id
                join e in CSISContext.Emp_Master on s.Mem_Id equals e.Mem_Id
                join m in CSISContext.mem_master on e.Mem_Id equals m.mem_id
                join i in CSISContext.Pay_Gen_Info.Where(i => i.BrCode == brCode) on e.Emp_Desgn_Id equals i.Pay_Info_Id into info
                from i in info.DefaultIfEmpty()
                where s.BrCode == brCode && p.BrCode == brCode && e.BrCode == brCode && m.brcode == brCode
                    && s.Mem_Id == empId && p.Pay_Id == payId && p.Pay_Des == "P"
                    && !s.Pay_Delete && !p.Pay_Delete && s.Voc_Status == "V"
                select new rptEmpPayBill { Mem_Id = empId, MemberName = m.membername, Emp_Desgn = i.Pay_Info_Name ?? e.Emp_Desgn,
                    Emp_Scale = e.Emp_Scale, Dob = m.dob, Doj = m.doj, Dor = m.dor, Pay_Month = p.Pay_Month, Pay_Year = p.Pay_Year,
                    Pay_Basic_Earned = s.Pay_Basic_Earned, Pay_GradePay_Earned = s.Pay_GradePay_Earned, Pay_PP_Earned = s.Pay_PP_Earned,
                    Pay_DA_Earned = s.Pay_DA_Earned, Pay_PF = s.Pay_PF, Pay_VPF = s.Pay_VPF, Pay_Net = s.Pay_Net,
                    Pay_Tot_Allowance = s.Pay_Tot_Allowance, Pay_Tot_Deductions = s.Pay_Tot_Deductions }).SingleOrDefaultAsync();
            if (header == null) return [];

            var names = CSISContext.Pay_All_Ded_Master.Where(a => a.BrCode == brCode);
            var lines = await (from t in CSISContext.Pay_Slip_Trn
                join c in CSISContext.Pay_Components.Where(c => c.BrCode == brCode) on t.Component_Id equals c.Component_Id into components
                from c in components.DefaultIfEmpty()
                join a in names on t.All_Id equals a.All_Id into allowances
                from a in allowances.DefaultIfEmpty()
                join d in names on t.Ded_Id equals d.All_Id into deductions
                from d in deductions.DefaultIfEmpty()
                join l in CSISContext.Fin_Ledger.Where(l => l.BrCode == brCode) on t.Led_Id equals l.Led_Id into ledgers
                from l in ledgers.DefaultIfEmpty()
                join loan in CSISContext.Loan_Master.Where(l => l.BrCode == brCode) on t.Loan_Id equals loan.Loan_Id into loans
                from loan in loans.DefaultIfEmpty()
                join scheme in CSISContext.Loan_Schemes.Where(s => s.BrCode == brCode) on loan.Scheme_Id equals scheme.Scheme_Id into schemes
                from scheme in schemes.DefaultIfEmpty()
                where t.BrCode == brCode && t.Pay_Id == payId && t.Mem_Id == empId && !t.PayTr_Delete && t.Voc_Status == "V"
                orderby c.Display_Order, t.Pay_tr_Id
                select new { t.Allowance_Amt, t.Deduction_Amt, t.Pay_Component_Type, c.Component_Code,
                    Allowance = c.Component_Name ?? a.All_Name ?? l.Led_Name,
                    Deduction = t.Pay_Component_Type == 2 ? c.Component_Name : t.Pay_Component_Type == 3 ? scheme.Scheme_Name :
                        t.Pay_Component_Type == 5 ? l.Led_Name : d.All_Name ?? scheme.Scheme_Name ?? l.Led_Name }).ToListAsync();

            // A migrated slip can mix a two-sided legacy row with individual payroll components.
            // Only fall back to header components which are absent from the corresponding side.
            List<(string? Name, double Amount)> earnings = [], deductionsList = [];
            void HeaderItem(string code, string label, double value, bool deduction = false)
            {
                if (value != 0 && !lines.Any(l => l.Component_Code == code && l.Pay_Component_Type == (deduction ? 2 : 1)))
                    (deduction ? deductionsList : earnings).Add((label, value));
            }
            HeaderItem("BP", "Basic pay", header.Pay_Basic_Earned);
            HeaderItem("GP", "Grade pay", header.Pay_GradePay_Earned);
            HeaderItem("PP", "Personal pay", header.Pay_PP_Earned);
            HeaderItem("DA", "Dearness allowance", header.Pay_DA_Earned);
            HeaderItem("PF", "Provident fund", header.Pay_PF, true);
            HeaderItem("VPF", "Voluntary provident fund", header.Pay_VPF, true);
            // The legacy backfill copied full basic pay. A partial month must show earned basic.
            bool migratedBasic = lines.Any(l => l.Pay_Component_Type == 0)
                && lines.Count(l => l.Pay_Component_Type == 1 && l.Component_Code == "BP") == 1;
            foreach (var line in lines)
            {
                double earned = migratedBasic && line.Pay_Component_Type == 1 && line.Component_Code == "BP"
                    ? header.Pay_Basic_Earned : line.Allowance_Amt;
                if (earned != 0) earnings.Add((line.Allowance ?? "Allowance", earned));
                if (line.Deduction_Amt != 0) deductionsList.Add((line.Deduction ?? "Deduction", line.Deduction_Amt));
            }
            List<rptEmpPayBill> rows = [];
            for (int i = 0; i < Math.Max(1, Math.Max(earnings.Count, deductionsList.Count)); i++)
            {
                var allowance = earnings.ElementAtOrDefault(i);
                var deduction = deductionsList.ElementAtOrDefault(i);
                rows.Add(header with { All_Name = allowance.Name, Allowance_Amt = allowance.Amount,
                    Decution_Name = deduction.Name, Deduction_Amt = deduction.Amount });
            }
            return rows;
        }
        public async Task<(List<rptEmpPF> pfList, string rateList)> GetEmpPFLedger(decimal empId, DateTime fromDate, DateTime toDate, string brCode)
        {
            var postings = CSISContext.Emp_Pf.Where(p => p.BrCode == brCode && p.Mem_Id == empId && !p.Pf_Delete && p.Voc_Status == "V");
            var opening = await postings.Where(p => p.Pf_Date < fromDate.Date).GroupBy(p => p.Mem_Id)
                .Select(g => new { Employee = g.Sum(p => p.Pf_Subscription + p.Vpf_Contribution - p.Pf_Withdrawn - p.Vpf_Withdrawn),
                    Society = g.Sum(p => p.Bpf_Contribution - p.Bpf_Withdrawn) }).SingleOrDefaultAsync();
            var rows = await (from p in postings
                              join m in CSISContext.mem_master on p.Mem_Id equals m.mem_id
                              where m.brcode == brCode && p.Pf_Date >= fromDate.Date && p.Pf_Date < toDate.Date.AddDays(1)
                              orderby p.Pf_Date, p.Status, p.SlNo, p.Pf_Id
                              select new rptEmpPF { MemberName = m.membername, Emp_No = m.memberno, Pf_Date = p.Pf_Date!.Value,
                                  Pf_Subscription = p.Pf_Subscription + p.Vpf_Contribution, Pf_Withdrawn = p.Pf_Withdrawn + p.Vpf_Withdrawn,
                                  Epf_Interest = p.Epf_Interest, No_Of_Days = p.No_Of_Days, Pf_Product = p.Pf_Product,
                                  Bpf_Contribution = p.Bpf_Contribution, Bpf_Withdrawn = p.Bpf_Withdrawn, Bpf_Product = p.Bpf_Product,
                                  Bpf_Interest = p.Bpf_Interest }).ToListAsync();
            double employee = opening?.Employee ?? 0, society = opening?.Society ?? 0;
            foreach (var row in rows)
            {
                employee += row.Pf_Subscription - row.Pf_Withdrawn;
                society += row.Bpf_Contribution - row.Bpf_Withdrawn;
                row.Pf_Balance = employee;
                row.Bpf_Balance = society;
                row.Total_Balance = employee + society;
            }
            if (opening != null || rows.Count > 0)
                rows.Insert(0, new rptEmpPF { IsOpening = true, Pf_Date = fromDate.Date,
                    Pf_Balance = opening?.Employee ?? 0, Bpf_Balance = opening?.Society ?? 0,
                    Total_Balance = (opening?.Employee ?? 0) + (opening?.Society ?? 0) });
            var rates = await GetPFRoi(fromDate, toDate, brCode);
            return (rows, string.Join("\n", rates.Select(r => $"With effect from {r.Roi_Wef:dd-MM-yyyy} · Rate of interest {r.Roi}")));
        }
        public async Task<List<RateOfInterestVM>> GetPFRoi(DateTime fromDate, DateTime toDate, string brCode)
        {
            var rates = CSISContext.Pay_PF_ROITemplate.Where(r => r.BrCode == brCode && !r.Roi_Delete);
            var opening = await rates.Where(r => r.Roi_Wef < fromDate.Date).OrderByDescending(r => r.Roi_Wef)
                .Select(r => new RateOfInterestVM { Roi_Wef = r.Roi_Wef, Roi = r.Roi }).FirstOrDefaultAsync();
            var changes = await rates.Where(r => r.Roi_Wef >= fromDate.Date && r.Roi_Wef < toDate.Date.AddDays(1))
                .OrderBy(r => r.Roi_Wef).Select(r => new RateOfInterestVM { Roi_Wef = r.Roi_Wef, Roi = r.Roi }).ToListAsync();
            if (opening != null && !changes.Any(r => r.Roi_Wef.Date == fromDate.Date)) changes.Insert(0, opening);
            return changes;
        }
        public async Task<List<rptEmp12MonthsSalary>> GetEmployee12MonthsSalary(DateTime fromDate, DateTime toDate, string brCode)
        {
            var result = await (from s in CSISContext.Pay_Slip
                join m in CSISContext.mem_master on s.Mem_Id equals m.mem_id
                join e in CSISContext.Emp_Master on s.Mem_Id equals e.Mem_Id
                join p in CSISContext.Pay_Init on s.Pay_Id equals p.Pay_Id
                join i in CSISContext.Pay_Gen_Info.Where(i => i.BrCode == brCode) on e.Emp_Desgn_Id equals i.Pay_Info_Id into info
                from i in info.DefaultIfEmpty()
                where s.BrCode == brCode && m.brcode == brCode && e.BrCode == brCode && p.BrCode == brCode
                    && !s.Pay_Delete && !p.Pay_Delete && s.Voc_Status == "V"
                    && s.Pmt_Date >= fromDate.Date && s.Pmt_Date < toDate.Date.AddDays(1)
                orderby s.Mem_Id, p.Pay_Year, p.Pay_Month, p.Pay_Id, s.PaySlip_Id
                select new rptEmp12MonthsSalary
                {
                    Emp_Id = s.Mem_Id, MemberName = m.membername, Emp_Desgn = i.Pay_Info_Name ?? e.Emp_Desgn,
                    Pay_Month = p.Pay_Month, Pay_Year = p.Pay_Year, Pay_Des = p.Pay_Des,
                    Pay_Basic_Earned = s.Pay_Basic_Earned, Pay_GradePay_Earned = s.Pay_GradePay_Earned,
                    Pay_PP_Earned = s.Pay_PP_Earned, Pay_DA_Earned = s.Pay_DA_Earned,
                    Pay_Tot_Allowance = s.Pay_Tot_Allowance, Pay_PF = s.Pay_PF, Pay_VPF = s.Pay_VPF,
                    OtherDeductions = s.Pay_Tot_Deductions - s.Pay_PF - s.Pay_VPF,
                    Pay_Tot_Deductions = s.Pay_Tot_Deductions, Pay_Net = s.Pay_Net,
                    Pay_SLS = s.Pay_SLS, Pay_Exgratia = s.Pay_ExGratia, Pay_Bonus = s.Pay_Bonus
                }).ToListAsync();
            foreach (var salary in result)
            {
                // DA arrears store the calculation base in Basic Earned. Only the DA is payable.
                if (salary.Pay_Des == "D") salary.Pay_Basic_Earned = 0;
                salary.OtherAllowances = salary.Pay_Tot_Allowance - salary.Pay_Basic_Earned
                    - salary.Pay_GradePay_Earned - salary.Pay_PP_Earned - salary.Pay_DA_Earned;
                var month = new DateTime(salary.Pay_Year, salary.Pay_Month, 1).ToString("MMMM yyyy");
                var kind = salary.Pay_Des?.Trim() switch {
                    "P" => null, "D" => "DA arrears", "A" => "Salary arrears", "S" => "SLS",
                    "B" => "Bonus", "E" => "Ex gratia", var other => other
                };
                salary.SalaryMonth = string.IsNullOrEmpty(kind) ? month : $"{month} · {kind}";
            }
            return result;
        }
    }
}

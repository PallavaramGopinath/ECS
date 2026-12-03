using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed class CatalogueReportRepository(CSISContext db) : ICatalogueReportRepository
{
    public async Task<List<PendingMemberAmount>> PendingInterest(DateTime date, string branch)
    {
        var groups = await (from t in db.Deposit_Trn
                            join m in db.mem_master on t.Mem_Id equals m.mem_id
                            join p in db.Mem_Payable_Master on (decimal)t.Pble_Master_Id equals p.PbleMaster_Id
                            where t.BrCode == branch && m.brcode == branch && p.BrCode == branch && t.Is_Active
                                && p.PbleType == 2 && !p.Master_Delete && t.Trn_Date <= date
                            group t by new { m.memberno, m.membername, p.FromDate, p.ToDate } into g
                            where g.Sum(t => t.Interest_Calculated_Amount - t.Interest_Paid_Amount) > 0
                            select new { g.Key, amount = g.Sum(t => t.Interest_Calculated_Amount - t.Interest_Paid_Amount) }).ToListAsync();
        return groups.Select(g => new PendingMemberAmount(g.Key.memberno, g.Key.membername,
            $"{g.Key.FromDate:dd-MM-yyyy} to {g.Key.ToDate:dd-MM-yyyy}", 0, g.amount)).ToList();
    }

    public Task<List<rptFWDFWS>> FundSharing(decimal period, string branch) =>
        (from t in db.Deposit_Trn join m in db.mem_master on t.Mem_Id equals m.mem_id
         join p in db.Mem_Payable_Master on (decimal)t.Pble_Master_Id equals p.PbleMaster_Id
         where t.BrCode == branch && m.brcode == branch && p.BrCode == branch && p.PbleMaster_Id == period
             && p.PbleType == 3 && !p.Master_Delete && t.Is_Active && t.Interest_Calculated_Amount > 0
         orderby m.memberno, t.Trn_Id
         select new rptFWDFWS { MemberNo = m.memberno, PerNo = m.perno, MemberName = m.membername,
             FWD = t.Receipt_Amount, FWS = t.Interest_Calculated_Amount - t.Receipt_Amount, Total = t.Interest_Calculated_Amount }).ToListAsync();

    public Task<List<rptLoanOutstandingFactoryWise>> FactoryBalances(DateTime date, int loanType, string branch) =>
        (from t in db.Loan_Trn join l in db.Loan_Master on t.Loan_Id equals l.Loan_Id
         join m in db.mem_master on l.Mem_Id equals m.mem_id join office in db.Refer_Data on m.office_id equals office.ReferId
         where t.BrCode == branch && l.BrCode == branch && m.brcode == branch && office.BrCode == branch &&
             !m.memberdelete && m.memberstatus == 1 && !m.ismemexpired && !t.TrnTr_Delete && t.Voc_Status == "V" &&
             !l.Loan_Delete && l.Voc_Status == "V" && t.Trn_Date <= date && l.Loan_Type == loanType
         group t by new { m.memberno, m.membername, m.perno, office.ReferName } into g
         where g.Sum(t => t.Disb_Amt - t.PrlColl_Amt) > 0
         orderby g.Key.ReferName, g.Key.memberno
         select new rptLoanOutstandingFactoryWise { MemberNo = g.Key.memberno, MemberName = g.Key.membername,
             PerNo = g.Key.perno, ReferName = g.Key.ReferName, Loan_OS = g.Sum(t => t.Disb_Amt - t.PrlColl_Amt) }).ToListAsync();

    public async Task<List<rptLoanReimbursementApplication>> Reimbursements(CatalogueReportRequest request, string branch)
    {
        var maximum = await db.Loan_Schemes.Where(s => s.BrCode == branch && s.Loan_Type == request.LoanType &&
            !s.Scheme_Delete && s.Scheme_Id == request.SelectionId).Select(s => s.MaximumLoanAmount).SingleAsync();
        var pay = request.Applicants.ToDictionary(a => a.MemberNo.Trim());
        var numbers = pay.Keys.ToList();
        var members = await db.mem_master.Where(m => m.brcode == branch && !m.memberdelete && numbers.Contains(m.memberno!.Trim()))
            .Select(m => new { m.mem_id, m.memberno, m.perno, m.membername, m.tickettokengangno, m.dob, m.dor, m.bankname, m.sbaccountno, m.ifsccode }).ToListAsync();
        if (members.Count != numbers.Count) throw new ArgumentException("Unknown member number.");
        var ids = members.Select(m => m.mem_id).ToList();
        var balances = await (from t in db.Loan_Trn join l in db.Loan_Master on t.Loan_Id equals l.Loan_Id
            where l.BrCode == branch && t.BrCode == branch && !l.Loan_Delete && !t.TrnTr_Delete && l.Voc_Status == "V"
                && t.Voc_Status == "V" && l.Loan_Type == request.LoanType && t.Trn_Date <= request.To && ids.Contains(l.Mem_Id)
            group t by l.Mem_Id into g select new { g.Key, Balance = g.Sum(t => t.Disb_Amt - t.PrlColl_Amt) }).ToDictionaryAsync(x => x.Key, x => x.Balance);
        var byNumber = members.ToDictionary(m => m.memberno!.Trim());
        return request.Applicants.Select(a =>
        {
            var m = byNumber[a.MemberNo.Trim()];
            var balance = Math.Max(0, balances.GetValueOrDefault(m.mem_id));
            return new rptLoanReimbursementApplication { MemberNo = m.memberno, PerNo = m.perno, MemberName = m.membername,
                TokenNo = string.IsNullOrWhiteSpace(m.tickettokengangno) ? m.perno : m.tickettokengangno,
                Dob = m.dob, DOR = m.dor, SBAccountNo = m.sbaccountno, BankName = m.bankname, IFSCCode = m.ifsccode,
                GrossPay = a.GrossPay, NetPay = a.NetPay, GrossPay25Times = Math.Round(a.GrossPay * 25),
                GrossPay50Pecentage = Math.Round(a.GrossPay * .5), GrossPay25Percentage = Math.Round(a.GrossPay * .25),
                LoanOS = balance, NetLoanAmount = maximum - balance };
        }).ToList();
    }

    public async Task<List<DropdownItem>> Choices(int reportId, DateTime fromDate, DateTime to, int loanType, string branch)
    {
        switch (reportId)
        {
            case 15:
                var sanctions = await (from s in db.Loan_Sanction join m in db.mem_master on s.Mem_Id equals m.mem_id
                    join l in db.Loan_Schemes on s.Scheme_Id equals l.Scheme_Id
                    where s.BrCode == branch && m.brcode == branch && l.BrCode == branch && l.Loan_Type == loanType
                        && !s.LoanSanction_Delete && s.SanctionDate >= fromDate && s.SanctionDate <= to
                    orderby s.SanctionDate, s.LoanSanction_Id select new { s.LoanSanction_Id, s.SanctionDate, m.memberno, m.membername }).ToListAsync();
                return sanctions.Select(x => new DropdownItem { Value = x.LoanSanction_Id.ToString(), Text = $"{x.SanctionDate:dd-MM-yyyy} · {x.memberno} {x.membername}" }).ToList();
            case 108:
                return await db.Loan_Schemes.Where(s => s.BrCode == branch && !s.Scheme_Delete && s.Loan_Type == loanType)
                    .OrderBy(s => s.Scheme_Name).Select(s => new DropdownItem { Value = s.Scheme_Id.ToString(), Text = s.Scheme_Name }).ToListAsync();
            case 13:
                var periods = await db.Mem_Payable_Master.Where(p => p.BrCode == branch && !p.Master_Delete && p.PbleType == 3)
                    .OrderByDescending(p => p.ToDate).Select(p => new { p.PbleMaster_Id, p.FromDate, p.ToDate }).ToListAsync();
                return periods.Select(p => new DropdownItem { Value = p.PbleMaster_Id.ToString(), Text = $"{p.FromDate:dd-MM-yyyy} to {p.ToDate:dd-MM-yyyy}" }).ToList();
            case 146:
                var vouchers = await (from t in db.Mem_Trn join v in db.Fin_Voucher on t.Voc_Id equals v.Voc_Id
                    where t.BrCode == branch && v.BrCode == branch && !t.MemTrn_Delete && t.Voc_Status == "V" && t.IntPaid_Amt > 0
                        && v.Voc_Date >= fromDate && v.Voc_Date <= to && v.Voc_Status == "V" && !v.Voc_Delete
                    select new { v.Voc_Id, v.Voc_No, v.Voc_Date }).Distinct().OrderBy(v => v.Voc_Date).ThenBy(v => v.Voc_Id).ToListAsync();
                return vouchers.Select(v => new DropdownItem { Value = v.Voc_Id.ToString(), Text = $"{v.Voc_Date:dd-MM-yyyy} · {v.Voc_No}" }).ToList();
            default: return [];
        }
    }
}

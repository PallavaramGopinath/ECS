using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record LoanBookBalance(decimal Account, decimal Ordinary, decimal Penal);

public sealed partial class EcsDepositInterestRepository
{
    public async Task<List<LoanBookBalance>> LoanBooksAsync(string branch, DateOnly day, decimal[]? accounts)
    {
        var end=day.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return await db.Loan_Trn.AsNoTracking().Where(t=>t.BrCode==branch && !t.TrnTr_Delete &&
            t.Voc_Status=="V" && t.Trn_Date<end && (accounts==null || accounts.Contains(t.Loan_Id)))
            .GroupBy(t=>t.Loan_Id).Select(g=>new LoanBookBalance(g.Key,
                g.Sum(t=>(decimal)t.IntCalc_Amt-(decimal)t.IntColl_Amt),
                g.Sum(t=>(decimal)t.PICalc_Amt-(decimal)t.PIColl_Amt))).ToListAsync();
    }

    public Task<decimal[]> CoveredLoansAsync(string branch, DateOnly day) =>
        db.EcsInterestCoverage.Where(c=>c.BrCode==branch && c.Product=="LOAN" && c.Opening_Date<=day)
            .Select(c=>c.Account_Id).Distinct().ToArrayAsync();

    public Task<Dictionary<long,decimal>> EstimatesAsync(string branch, DateOnly day) =>
        db.Ecs41Projection.Where(p=>p.BrCode==branch && p.Due_Date>day &&
            db.EcsDayEndSummary.Any(s=>s.BrCode==branch && s.Final_Id==p.Demand_Id && s.BusinessDate<=day))
            .GroupBy(p=>p.Stream_Id).Select(g=>new { Id=g.Key, Amount=g.Sum(p=>p.Estimate) })
            .ToDictionaryAsync(x=>x.Id,x=>x.Amount);

    public async Task<List<LaterMemberPayment>> LaterMembersAsync(string branch,DepositSchedule schedule,DateTime through)
    {
        var keys=(schedule.MemberDeposits ?? []).Where(x=>x.ClosingUnpaid>0).Select(x=>(x.Member,x.Scheme)).ToHashSet();
        if (keys.Count==0) return [];
        var start=schedule.Through.Date.AddDays(1);
        var end=through.Date.AddDays(1);
        var payments=await db.Deposit_Trn.AsNoTracking().Where(t=>t.BrCode==branch && t.Is_Active &&
            t.Trn_Date>=start && t.Trn_Date<end && t.Interest_Paid_Amount!=0)
            .OrderBy(t=>t.Trn_Date).ThenBy(t=>t.Trn_Id)
            .Select(t=>new LaterMemberPayment(t.Mem_Id,t.Deposit_Id,t.Trn_Date,t.Voc_Id,(decimal)t.Interest_Paid_Amount)).ToListAsync();
        return payments.Where(x=>keys.Contains((x.Member,x.Scheme))).ToList();
    }
}

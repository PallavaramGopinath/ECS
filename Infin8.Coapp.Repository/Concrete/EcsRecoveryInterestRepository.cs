using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record DebtorMovement(decimal Member,decimal Ledger,DateTime Date,decimal Net);
public sealed record RecoveryProjection(Ecs41Projection Request,long Revision,decimal? Actual);

public sealed class EcsRecoveryInterestRepository(CSISContext context) : EcsInterestPostingRepository(context)
{
    public Task<List<DebtorMovement>> DebtorsAsync(string branch,decimal[] members,decimal[] ledgers) =>
        db.Mem_Trn.Where(t=>t.BrCode==branch && members.Contains(t.Mem_Id) && ledgers.Contains(t.Led_Id)
            && t.Trn_Type==1 && !t.MemTrn_Delete && t.Voc_Status=="V" && (t.Pmt_Amt!=0 || t.Rpt_Amt!=0))
            .GroupBy(t=>new {t.Mem_Id,t.Led_Id,t.Trn_Date.Date})
            .Select(g=>new DebtorMovement(g.Key.Mem_Id,g.Key.Led_Id,g.Key.Date,
                g.Sum(t=>(decimal)t.Pmt_Amt-(decimal)t.Rpt_Amt))).ToListAsync();

    public Task<List<Ecs41SundryLink>> LinksAsync(string branch,decimal demandId) =>
        (from l in db.Ecs41SundryLink.AsNoTracking()
         join t in db.Mem_Trn on l.Mem_Trn_Id equals t.Mem_Trn_Id
         where l.BrCode==branch && l.Demand_Id==demandId && t.BrCode==branch && t.Mem_Id==l.Mem_Id &&
             t.Led_Id==l.Led_Id && t.Demand_Amt==l.Amount && t.Trn_Type==1 && t.Status=="D" &&
             DateOnly.FromDateTime(t.Trn_Date)==l.Due_Date && t.Pmt_Amt==0 && t.Rpt_Amt==0 &&
             !t.MemTrn_Delete && t.Voc_Status=="V"
         select l).ToListAsync();

    public async Task<List<RecoveryProjection>> ProjectionsAsync(string branch, decimal demandId)
    {
        var projections=await db.Ecs41Projection.AsNoTracking().Where(p=>p.BrCode==branch && p.Demand_Id==demandId).ToListAsync();
        if (projections.Count==0) return [];
        var ids=projections.Select(p=>p.Detail_Id).Distinct().ToArray();
        var results=(await db.Ecs41ProjectionResult.AsNoTracking().Where(p=>p.BrCode==branch && ids.Contains(p.Detail_Id))
            .ToListAsync()).ToLookup(p=>(p.Detail_Id,p.Stream_Id));
        return projections.Select(p=>
        {
            var last=results[(p.Detail_Id,p.Stream_Id)].MaxBy(r=>r.Revision);
            return new RecoveryProjection(p,last?.Revision??0,last?.Actual);
        }).ToList();
    }

    public Task<string> OriginalAsync(string branch,decimal demandId) =>
        db.EcsDayEndSummary.Where(s=>s.BrCode==branch && s.Final_Id==demandId && s.Outcome=="final")
            .Select(s=>s.Response).SingleAsync();

    public Task<bool> LaterCloseAsync(string branch,DateOnly due) =>
        db.EcsDayEndSummary.AnyAsync(s=>s.BrCode==branch && s.Due_Date>due);

    public Task<List<EcsInterestCoverage>> DepositStreamsAsync(string branch,decimal[] members) =>
        db.EcsInterestCoverage.AsNoTracking().Where(c=>c.BrCode==branch && members.Contains(c.Member_Id) &&
            (c.Product=="D" || c.Product=="RD") && c.Head=="ordinary").ToListAsync();

    public Task<List<EcsInterestEvent>> IntervalsAsync(string branch,long[] streams,DateOnly start,DateOnly end) =>
        db.EcsInterestEvent.AsNoTracking().Where(e=>e.BrCode==branch && streams.Contains(e.Stream_Id)
            && e.Period_End>start && e.Period_Start<end && (e.Kind=="earning" || e.Kind=="checkpoint"))
            .OrderBy(e=>e.Period_Start).ToListAsync();

    public Task<List<decimal>> ClosedAsync(string branch,decimal[] ids) =>
        db.Loan_Master.Where(l=>l.BrCode==branch && ids.Contains(l.Loan_Id) && l.IsAccountClosed &&
            !l.Loan_Delete && l.Voc_Status=="V").Select(l=>l.Loan_Id).ToListAsync();

    public async Task<bool> DependsOnAsync(string branch,EcsRecoveryReceipts receipts)
    {
        var rows=receipts.LoanTrns.Select(t=>t.Trn_Id).ToArray();
        if (await db.EcsInterestAllocation.AnyAsync(a=>a.BrCode==branch && a.Destination_Type=="loan_trn"
            && rows.Contains(a.Destination_Id))) return true;
        var loans=receipts.LoanTrns.Select(t=>t.Loan_Id).ToArray();
        var rd=receipts.RdTrns.Select(t=>t.TD_Id).ToArray();
        var members=receipts.DepositTrns.Select(t=>t.Mem_Id).ToArray();
        var streams=await db.EcsInterestCoverage.AsNoTracking().Where(c=>c.BrCode==branch &&
            (c.Product=="LOAN" && loans.Contains(c.Account_Id) || c.Product=="RD" && rd.Contains(c.Account_Id) ||
             c.Product=="D" && members.Contains(c.Member_Id))).ToListAsync();
        return streams.Any(c=>c.Product switch
        {
            "LOAN"=>receipts.LoanTrns.Any(t=>t.Loan_Id==c.Account_Id && DateOnly.FromDateTime(t.Trn_Date)<c.First_Uncovered),
            "RD"=>receipts.RdTrns.Any(t=>t.TD_Id==c.Account_Id && DateOnly.FromDateTime(t.Trn_Date)<c.First_Uncovered),
            _=>receipts.DepositTrns.Any(t=>t.Mem_Id==c.Member_Id && t.Deposit_Id==c.Account_Id &&
                DateOnly.FromDateTime(t.Trn_Date)<c.First_Uncovered)
        });
    }
}

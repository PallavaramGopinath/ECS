using Infin8.Coapp.Models;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record RecoveryControl(decimal Id, DateTime Posted, decimal Receipts, decimal Payments);
public sealed record DemandTrace(decimal Id,DateTime Due,string Status,int DemandRows,int Receipts,
    List<DateTime> EffectiveDates,List<decimal> PendingOffices,List<decimal> SavedOffices,
    List<RecoveryControl> Vouchers,List<decimal> MissingVouchers);
public sealed record NextPeriodReview(List<DemandTrace> Masters,List<DateOnly> VerifiedZeroDates);

public sealed partial class EcsFinalDemandRepository
{
    public async Task<List<RecoveryControl>> VoucherControlsAsync(string branch,decimal[] ids)
    {
        if(ids.Length==0) return [];
        var rows=await (from v in db.Fin_Voucher
            join t in db.Fin_Voucher_Trn on v.Voc_Id equals t.Voc_Id
            where v.BrCode==branch && t.BrCode==branch && ids.Contains(v.Voc_Id)
                && !v.Voc_Delete && !t.FinVocTr_Delete && v.Voc_Status=="V" && t.Voc_Status=="V"
            select new { v.Voc_Id,v.Voc_Date,t.Voc_Rpt,t.Voc_Pmt }).ToListAsync();
        return rows.GroupBy(x=>(x.Voc_Id,x.Voc_Date)).OrderBy(g=>g.Key.Voc_Id)
            .Select(g=>new RecoveryControl(g.Key.Voc_Id,g.Key.Voc_Date,
                g.Sum(x=>(decimal)x.Voc_Rpt),g.Sum(x=>(decimal)x.Voc_Pmt))).ToList();
    }

    public async Task<NextPeriodReview> NextPeriodAsync(string branch,DateTime first)
    {
        var end=first.AddMonths(1);
        var zero=Infin8.Coapp.Utility.BranchScopedId.Floor(branch);
        var masters=await db.Mem_Demand_Master.AsNoTracking().Where(m=>m.BrCode==branch &&
            !m.DemandMaster_Delete && m.Voc_Status=="V" && m.DemandDate>=first && m.DemandDate<end)
            .OrderBy(m=>m.Demand_Id).ToListAsync();
        var startDay=DateOnly.FromDateTime(first);
        var zeros=await db.EcsDayEndSummary.Where(s=>s.BrCode==branch && s.Outcome=="zero" &&
            s.Due_Date>=startDay && s.Due_Date<startDay.AddMonths(1)).Select(s=>s.Due_Date!.Value).ToListAsync();
        List<DemandTrace> traces=[];
        foreach(var m in masters)
        {
            var id=m.Demand_Id;
            var offices=await db.Mem_Demand_Status.AsNoTracking().Where(s=>s.BrCode==branch &&
                s.Demand_Id==id && s.is_Active).OrderBy(s=>s.Office_Id).ToListAsync();
            var loans=await db.Loan_Trn.Where(t=>t.BrCode==branch && t.Demand_Id==id && !t.TrnTr_Delete && t.Voc_Status=="V")
                .Select(t=>new { t.Trn_Date,t.Trn_Status,t.Voc_Id }).ToListAsync();
            var deposits=await db.Deposit_Trn.Where(t=>t.BrCode==branch && t.Demand_Id==id && t.Is_Active)
                .Select(t=>t.Trn_Date).Distinct().ToListAsync();
            var terms=await db.TermDeposit_Trn.Where(t=>t.BrCode==branch && t.Demand_Id==id && !t.TD_Delete && t.Voc_Status=="V")
                .Select(t=>t.Trn_Date).Distinct().ToListAsync();
            var links=offices.Select(s=>s.Voc_Id).Concat(loans.Select(t=>t.Voc_Id)).Where(v=>v>0 && v!=zero).Distinct().ToArray();
            var controls=await VoucherControlsAsync(branch,links);
            var status=m.IsDemandUpdated ? (m.Ecs41_Origin=="final" ? "posted final" : "posted legacy") :
                m.Ecs41_Origin=="preliminary" && !m.IsRecoveryUpdated && !m.IsRecoveryAppropriated &&
                offices.Count>0 && !offices.Any(s=>s.Is_Appropriated || s.Is_Recovery_Saved) ? "preliminary" : "unposted";
            traces.Add(new(id,m.DemandDate!.Value,status,loans.Count(x=>x.Trn_Status=="D"),loans.Count(x=>x.Trn_Status=="R"),
                loans.Select(x=>x.Trn_Date).Concat(deposits).Concat(terms).Distinct().Order().ToList(),
                offices.Where(s=>!s.Is_Recovery_Saved).Select(s=>s.Office_Id).ToList(),
                offices.Where(s=>s.Is_Recovery_Saved).Select(s=>s.Office_Id).ToList(),controls,
                links.Except(controls.Select(v=>v.Id)).ToList()));
        }
        return new(traces,zeros);
    }

    public Task<decimal[]> FutureRateLoansAsync(string branch,DateTime day) =>
        db.Loan_Roi.Where(r=>r.BrCode==branch && !r.Loanroi_Delete && r.Voc_Status=="V" &&
            r.Agency=="S" && r.Roi_Wef>day && r.Roi!=0).Select(r=>r.Loan_Id).Distinct().ToArrayAsync();
}

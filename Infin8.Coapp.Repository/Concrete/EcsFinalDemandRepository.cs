using Infin8.Coapp.Models;
using Infin8.Coapp.Utility;
using Microsoft.EntityFrameworkCore;

namespace Infin8.Coapp.Repository;

public sealed record DemandPeriod(DateTime Due, DateTime Next, decimal? Preliminary);
public sealed record DemandPenaltyHistory(Dictionary<(decimal,int),decimal> Deposit,
    Dictionary<decimal,decimal> Rd, Dictionary<decimal,decimal> RdDemand);

public sealed partial class EcsFinalDemandRepository(CSISContext context) : EcsInterestPostingRepository(context)
{
    public Task<HashSet<decimal>> ScheduledAsync(string branch,decimal year) =>
        (from m in db.Mem_Demand_Master join b in db.Business_Day on m.DemandDate equals (DateTime?)b.Calendar_Date
         where m.BrCode==branch && b.BrCode==branch && b.Yr_Id==year && !b.Calendar_Delete &&
             m.Ecs41_Origin=="final" && m.IsDemandUpdated && !m.DemandMaster_Delete && m.Voc_Status=="V"
         select m.Demand_Id).ToHashSetAsync();

    public Task<HashSet<long>> DemandedAsync(string branch,long[] events) =>
        db.EcsInterestAllocation.Where(a=>a.BrCode==branch && a.Kind=="demand" && events.Contains(a.Event_Id)
            && !db.EcsInterestAllocation.Any(x=>x.BrCode==branch && x.Reverses==a.Allocation_Id))
            .Select(a=>a.Event_Id).ToHashSetAsync();

    public async Task<DemandPeriod> PeriodAsync(string branch, DateTime closing, bool checkRecovery)
    {
        var masters = await db.Mem_Demand_Master.AsNoTracking().Where(m => m.BrCode == branch &&
            !m.DemandMaster_Delete && m.Voc_Status == "V").ToListAsync();
        var zeros = await db.EcsDayEndSummary.AsNoTracking().Where(s => s.BrCode == branch && s.Outcome=="zero").ToListAsync();
        var period = Resolve(closing,masters,zeros);
        if (!checkRecovery) return period;
        var ids = masters.Select(m => m.Demand_Id).ToArray();
        var inconsistent=await (from d in db.Mem_Demand
            join m in db.Mem_Demand_Master on d.Demand_Id equals m.Demand_Id
            where d.BrCode==branch && m.BrCode==branch && d.Is_Active && !m.DemandMaster_Delete &&
                m.Ecs41_Origin=="final" && m.IsRecoveryUpdated && !d.Stop_Demand && !d.Is_Recovery_Saved
            select new {d.Id,d.Demand_Id}).FirstOrDefaultAsync();
        if (inconsistent!=null)
            throw new InvalidOperationException($"Check recovery flags for demand {inconsistent.Demand_Id}, detail {inconsistent.Id}.");
        var statuses = (await db.Mem_Demand_Status.AsNoTracking().Where(s => s.BrCode==branch && s.is_Active &&
            ids.Contains(s.Demand_Id)).ToListAsync()).ToLookup(s => s.Demand_Id);
        var details = (await db.Mem_Demand.AsNoTracking().Where(d => d.BrCode==branch && d.Is_Active && ids.Contains(d.Demand_Id))
            .Select(d => d.Demand_Id).Distinct().ToListAsync()).ToHashSet();
        foreach (var m in masters.OrderByDescending(x => x.DemandDate))
        {
            var offices = statuses[m.Demand_Id].ToList();
            if (!details.Contains(m.Demand_Id) || offices.Count==0 || offices.GroupBy(o=>o.Office_Id).Any(g=>g.Count()!=1))
                throw new InvalidOperationException($"Check demand lines and offices for {m.DemandDate:dd-MM-yyyy}.");
            if (m.Demand_Id == period.Preliminary)
            {
                if (m.IsRecoveryUpdated || m.IsRecoveryAppropriated || offices.Any(o=>o.Is_Appropriated || o.Is_Recovery_Saved))
                    throw new InvalidOperationException($"Preliminary demand {m.Demand_Id} already has recovery activity.");
                continue;
            }
            var pending = offices.FirstOrDefault(o=>!o.Is_Recovery_Saved);
            if (pending != null || !m.IsRecoveryUpdated)
                throw new InvalidOperationException($"Incomplete recovery for {m.DemandDate:dd-MM-yyyy}, office {pending?.Office_Id}.");
        }
        return period;
    }

    public static DemandPeriod Resolve(DateTime day, IEnumerable<Mem_Demand_Master> live, IEnumerable<EcsDayEndSummary> zeros)
    {
        var first = new DateTime(day.Year,day.Month,1).AddMonths(1);
        var history = new List<(DateTime Due,DateTime Next)>();
        decimal? preliminary=null;
        foreach (var m in live)
        {
            var date=m.DemandDate?.Date ?? throw new InvalidOperationException($"Missing demand date {m.Demand_Id}.");
            if (date>=first && date<first.AddMonths(1) && !m.IsDemandUpdated &&
                m.Ecs41_Origin=="preliminary" && preliminary==null)
            {
                preliminary=m.Demand_Id;
                continue;
            }
            if (date>=first || !m.IsDemandUpdated || m.Ecs41_Origin=="preliminary")
                throw new InvalidOperationException($"Conflicting or unposted demand {m.Demand_Id} for {date:dd-MM-yyyy}.");
            history.Add((date,m.NextDemandDate?.Date ?? throw new InvalidOperationException($"Missing next date for {date:d}.")));
        }
        history.AddRange(zeros.Select(s=>(s.Due_Date!.Value.ToDateTime(TimeOnly.MinValue),s.Next_Date!.Value.ToDateTime(TimeOnly.MinValue))));
        history.Sort((a,b)=>a.Due.CompareTo(b.Due));
        for (int i=1;i<history.Count;i++)
            if (history[i-1].Next!=history[i].Due || history[i-1].Due>=history[i].Due)
                throw new InvalidOperationException($"Check demand schedule at {history[i].Due:dd-MM-yyyy}.");
        var due=history.Count==0 ? first : history[^1].Next;
        if (due<first || due>=first.AddMonths(1) || preliminary!=null && live.Single(m=>m.Demand_Id==preliminary).DemandDate?.Date!=due)
            throw new InvalidOperationException($"Expected a demand in {first:MMM yyyy}, scheduled {due:dd-MM-yyyy}.");
        var next=due.AddMonths(1);
        if (due.Day==DateTime.DaysInMonth(due.Year,due.Month)) next=new(next.Year,next.Month,DateTime.DaysInMonth(next.Year,next.Month));
        return new(due,next,preliminary);
    }

    public async Task<long> VersionAsync(string branch, DateTime due) =>
        (await db.Mem_Demand_Master.Where(m=>m.BrCode==branch && m.DemandDate==due).MaxAsync(m=>m.Ecs41_Version) ?? 0)+1;

    public async Task<decimal> YearAsync(string branch, DateTime due)
    {
        var years=await db.Business_Day.Where(b=>b.BrCode==branch && b.Calendar_Date==due && !b.Calendar_Delete)
            .Select(b=>b.Yr_Id).ToListAsync();
        return years.Count==1 && years[0]>0 ? years[0] : throw new InvalidOperationException($"Check calendar year for {due:d}.");
    }

    public async Task<DemandPenaltyHistory> PenaltiesAsync(string branch, DateTime due)
    {
        var from=new DateTime(due.Year,due.Month,1);
        var end=from.AddMonths(1);
        var dep=await db.Deposit_Trn.Where(t=>t.BrCode==branch && t.Is_Active &&
            t.Penal_Interest_Calculated_Date>=from && t.Penal_Interest_Calculated_Date<end)
            .Select(t=>new {t.Mem_Id,t.Deposit_Id,t.Penal_Interest_Calculated_Amount}).ToListAsync();
        var rd=await db.TermDeposit_Trn.Where(t=>t.BrCode==branch && !t.TD_Delete && t.Voc_Status=="V" &&
            t.PenalAppliedDate>=from && t.PenalAppliedDate<end).Select(t=>new {t.TD_Id,t.PenalCalculatedAmount}).ToListAsync();
        var totals=await db.TermDeposit_Trn.Where(t=>t.BrCode==branch && !t.TD_Delete && t.Voc_Status=="V" &&
            t.Trn_Date<due && t.DepositDemandAmount!=0).GroupBy(t=>t.TD_Id)
            .Select(g=>new {Id=g.Key,Amount=g.Sum(t=>(decimal)t.DepositDemandAmount)}).ToListAsync();
        return new(dep.GroupBy(x=>(x.Mem_Id,x.Deposit_Id)).ToDictionary(g=>g.Key,g=>g.Sum(x=>(decimal)x.Penal_Interest_Calculated_Amount)),
            rd.GroupBy(x=>x.TD_Id).ToDictionary(g=>g.Key,g=>g.Sum(x=>(decimal)x.PenalCalculatedAmount)),
            totals.ToDictionary(x=>x.Id,x=>x.Amount));
    }

    public async Task<Dictionary<(decimal,decimal),decimal>> BalancesAsync(string branch, decimal[] members, decimal[] ledgers)
    {
        var totals=await db.Mem_Trn.Where(t=>t.BrCode==branch && members.Contains(t.Mem_Id) && ledgers.Contains(t.Led_Id)
            && t.Trn_Type==1 && t.Voc_Status=="V" && !t.MemTrn_Delete).GroupBy(t=>new {t.Mem_Id,t.Led_Id})
            .Select(g=>new {g.Key.Mem_Id,g.Key.Led_Id,Amount=g.Sum(t=>(decimal)t.Pmt_Amt-(decimal)t.Rpt_Amt)}).ToListAsync();
        return totals.ToDictionary(t=>(t.Mem_Id,t.Led_Id),t=>t.Amount);
    }

    public async Task AssignSundryAsync(string branch,List<Mem_Trn> rows)
    {
        var ledgers=rows.Select(t=>t.Led_Id).Distinct().ToArray();
        var members=rows.Select(t=>t.Mem_Id).Distinct().ToArray();
        var mappings=await (from s in db.Map_SuspenseAccounts join l in db.Fin_Ledger on s.Led_Id equals l.Led_Id
            where s.BrCode==branch && l.BrCode==branch && !l.Led_Delete && ledgers.Contains(l.Led_Id)
            select new {s.Led_Id,s.Sus_Type}).ToListAsync();
        foreach(var id in ledgers)
            if(mappings.Count(x=>x.Led_Id==id)!=1 || !mappings.Any(x=>x.Led_Id==id && x.Sus_Type==1))
                throw new InvalidOperationException($"Check debtor mapping {branch}/{id}.");
        var all=db.Mem_Trn.Where(t=>t.BrCode==branch);
        var floor=BranchScopedId.Floor(branch);
        var last=await all.Where(t=>t.Mem_Trn_Id>=floor && t.Mem_Trn_Id<=floor+BranchScopedId.MaxRunningNumber)
            .MaxAsync(t=>(decimal?)t.Mem_Trn_Id);
        var serials=(await all.Where(t=>t.Trn_Type==1 && members.Contains(t.Mem_Id) && ledgers.Contains(t.Led_Id))
            .GroupBy(t=>new {t.Mem_Id,t.Led_Id}).Select(g=>new {g.Key.Mem_Id,g.Key.Led_Id,N=g.Max(t=>t.Trn_SlNo)})
            .ToListAsync()).ToDictionary(x=>(x.Mem_Id,x.Led_Id),x=>x.N);
        foreach(var t in rows)
        {
            t.Mem_Trn_Id=BranchScopedId.Next(branch,last);
            last=t.Mem_Trn_Id;
            t.Trn_SlNo=serials.GetValueOrDefault((t.Mem_Id,t.Led_Id))+1;
        }
    }

    public async Task<EcsDayEndSummary> SummaryAsync(string branch,DateTime day,decimal year,decimal user,bool closing)
    {
        var date=DateOnly.FromDateTime(day);
        var events=await (from e in db.EcsInterestEvent join c in db.EcsInterestCoverage on e.Stream_Id equals c.Stream_Id
            where c.BrCode==branch && e.BrCode==branch && e.BusinessDate==date && e.Source=="day_end"
            select new {c.Product,c.Account_Id,c.Member_Id,c.Direction,e.Head,e.Kind,e.Amount}).ToListAsync();
        decimal Sum(string direction,string head)=>events.Where(e=>e.Direction==direction &&
            (head=="correction" ? e.Kind=="correction" : e.Head==head && e.Kind=="earning")).Sum(e=>e.Amount);
        var s=new EcsDayEndSummary { BrCode=branch,BusinessDate=date,Yr_Id=year,Usr_Id=user,
            Completed_At=DateTime.SpecifyKind(DateTime.UtcNow,DateTimeKind.Unspecified),Rule_Version="demand-41a-v1",
            Outcome=closing?"zero":"ordinary",Cutoff=closing?new DateOnly(day.Year,day.Month,1).AddMonths(1):date.AddDays(1),
            Account_Count=events.Select(e=>(e.Product,e.Account_Id,e.Member_Id)).Distinct().Count(),
            Head_Counts=System.Text.Json.JsonSerializer.Serialize(events.GroupBy(e=>$"{e.Product}/{e.Head}/{e.Kind}")
                .ToDictionary(g=>g.Key,g=>g.Count())),
            Payable_Ordinary=Sum("payable","ordinary"),Payable_Penal=Sum("payable","penal"),Payable_Correction=Sum("payable","correction"),
            Receivable_Ordinary=Sum("receivable","ordinary"),Receivable_Penal=Sum("receivable","penal"),Receivable_Correction=Sum("receivable","correction") };
        s.Payable_Total=s.Payable_Ordinary+s.Payable_Penal+s.Payable_Correction;
        s.Receivable_Total=s.Receivable_Ordinary+s.Receivable_Penal+s.Receivable_Correction;
        return s;
    }

    public async Task VerifyPostingAsync(string branch,decimal id,decimal year, DateTime due,
        List<Loan_Trn> loans,List<Deposit_Trn> deposits,List<TermDeposit_Trn> rds)
    {
        var zero=BranchScopedId.Floor(branch);
        var l=await db.Loan_Trn.AsNoTracking().Where(t=>t.BrCode==branch && t.Demand_Id==id).ToDictionaryAsync(t=>t.Loan_Id);
        var d=(await db.Deposit_Trn.AsNoTracking().Where(t=>t.BrCode==branch && t.Demand_Id==id).ToListAsync())
            .ToDictionary(t=>(t.Mem_Id,t.Deposit_Id));
        var r=await db.TermDeposit_Trn.AsNoTracking().Where(t=>t.BrCode==branch && t.Demand_Id==id).ToDictionaryAsync(t=>t.TD_Id);
        if (loans.Count!=l.Count || deposits.Count!=d.Count || rds.Count!=r.Count ||
            loans.Any(x=>!l.TryGetValue(x.Loan_Id,out var t) || t.Prl_Dem!=x.Prl_Dem || t.IntCalc_Amt!=x.IntCalc_Amt || t.PICalc_Amt!=x.PICalc_Amt
                || t.Voc_Id!=zero || t.Yr_Id!=year || t.Trn_Date!=due || t.IntCalc_Date!=due || t.PICalc_Date!=x.PICalc_Date
                || t.Trn_Status!="D" || t.Voc_Status!="V" || t.TrnTr_Delete) ||
            deposits.Any(x=>!d.TryGetValue((x.Mem_Id,x.Deposit_Id),out var t) || t.Demand_Amount!=x.Demand_Amount
                || t.Penal_Interest_Calculated_Amount!=x.Penal_Interest_Calculated_Amount || !t.Is_Active
                || t.Voc_Id!=zero || t.Yr_Id!=year || t.Trn_Date!=due || t.Status!="D") ||
            rds.Any(x=>!r.TryGetValue(x.TD_Id,out var t) || t.DepositDemandAmount!=x.DepositDemandAmount
                || t.PenalCalculatedAmount!=x.PenalCalculatedAmount || t.TD_Delete || t.Voc_Status!="V"
                || t.Voc_Id!=zero || t.Yr_Id!=year || t.Trn_Date!=due))
            throw new InvalidOperationException($"Demand posting reconciliation failed for {branch}/{id}.");
    }
}

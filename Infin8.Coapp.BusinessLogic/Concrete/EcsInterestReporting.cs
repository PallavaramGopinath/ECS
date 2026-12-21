using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using static Infin8.Coapp.BusinessLogic.EcsDailyLoanInterest;

namespace Infin8.Coapp.BusinessLogic;

public sealed partial class EcsDepositInterestHandler
{
    public static DateOnly April(DateOnly day) => new(day.Year-(day.Month<4 ? 1 : 0),4,1);

    public static InterestBalance LoanBalance(EcsInterestCoverage c, LoanInterestHistory history,
        DateOnly day, decimal ledger, decimal estimate)
    {
        var start=April(day);
        var events=history.Events[c.Stream_Id].Where(e=>e.BusinessDate<=day).ToList();
        var payments=history.Allocations[c.Stream_Id];
        var periods=Periods(events,payments,day);
        var prior=Periods(events,payments,start.AddDays(-1));
        var split=Balance(periods,day);
        // A reversal this year of an earlier payment belongs to this year's net settlement.
        return new("LOAN",c.Account_Id,c.Member_Id,c.Head,
            prior.Sum(x=>x.Unpaid)+events.Where(e=>e.Kind=="opening" && e.BusinessDate>=start).Sum(e=>e.Amount),
            events.Where(e=>e.Kind=="earning" && e.BusinessDate>=start).Sum(e=>e.Amount),
            events.Where(e=>e.Kind=="correction" && e.BusinessDate>=start).Sum(e=>e.Amount),
            periods.Sum(x=>x.Settled)-prior.Sum(x=>x.Settled),ledger,split.Due,split.Unreleased,split.Overdue,estimate,
            c.Reconciled_By==null || c.Direction!="receivable" ? "Review opening coverage" : null);
    }

    public async Task<List<InterestBalance>> LoansAsync(string branch, DateOnly day, decimal[]? ids=null)
    {
        if (await Repository.CutoverAsync(branch,day)==null || !await IsEcs(branch)) return [];
        var books=(await Repository.LoanBooksAsync(branch,day,ids)).ToDictionary(t=>t.Account);
        ids ??= await Repository.CoveredLoansAsync(branch,day);
        var history=await work.DailyLoanInterest.HistoryAsync(branch,ids,day);
        var forecasts=await Repository.EstimatesAsync(branch,day);
        List<InterestBalance> rows=[];
        var covered=new HashSet<(decimal,string)>();
        foreach(var c in history.Coverage.Where(c=>c.Opening_Date<=day).OrderBy(c=>c.Account_Id).ThenBy(c=>c.Head))
        {
            var book=books.GetValueOrDefault(c.Account_Id);
            decimal ledger=(c.Head==Ordinary ? book?.Ordinary : book?.Penal) ?? 0;
            var row=LoanBalance(c,history,day,ledger,forecasts.GetValueOrDefault(c.Stream_Id));
            rows.Add(book==null ? row with { Warning="Missing verified ledger" } : row);
            covered.Add((c.Account_Id,c.Head));
        }
        foreach(var b in books.Values)
            foreach(var (head,value) in new[]{(Ordinary,b.Ordinary),(Penal,b.Penal)})
                if(value!=0 && !covered.Contains((b.Account,head)))
                    rows.Add(new("LOAN",b.Account,0,head,0,0,0,0,value,0,0,Warning:"Missing coverage"));
        return rows;
    }

    public async Task<InterestReview> ReviewAsync(string branch, DateTime date)
    {
        var day=DateOnly.FromDateTime(date);
        var s=await work.FinalDemand.CompletedAsync(branch,day);
        return new(await LoansAsync(branch,day),s==null ? null :
            new(s.Payable_Total,s.Receivable_Total,s.Payable_Penal,s.Receivable_Penal,
                s.Payable_Correction,s.Receivable_Correction,s.Cutoff),
            s?.Year_Reconciliation==null ? null : JsonSerializer.Deserialize<AnnualInterest>(s.Year_Reconciliation,
                new JsonSerializerOptions { PropertyNameCaseInsensitive=true }));
    }

    public static void ApplyDue(rptLoanDCB r, InterestBalance closing, InterestBalance? prior)
    {
        if(!closing.Balanced || prior?.Balanced==false)
            throw new InvalidOperationException($"Reconcile loan {r.Loan_Id} {closing.Head} before calculating demand.");
        if(closing.Head==Ordinary)
        {
            if(prior!=null) r.ArrIntDem=(double)prior.Due;
            r.IntBal=(double)closing.Due;
            r.TotalIntDem=r.IntBal+r.IntColl_Amt;
            r.CurrIntDem=r.TotalIntDem-r.ArrIntDem;
        }
        else if(closing.Head==Penal)
        {
            if(prior!=null) r.ArrPIDem=(double)prior.Due;
            r.PIBal=(double)closing.Due;
            r.TotalPIDem=r.PIBal+r.PIColl_Amt;
            r.CurrPIDem=r.TotalPIDem-r.ArrPIDem;
        }
        var total=r.TotalPrlDem+r.TotalIntDem+r.TotalPIDem+r.TotalIODDem;
        r.Recper=total>0 ? 100*(r.PrlColl_Amt+r.IntColl_Amt+r.PIColl_Amt+r.IODColl_Amt+r.AdvPrlBefore)/total : 0;
    }

    public Task<List<LaterMemberPayment>> LaterMembersAsync(string branch,DepositSchedule schedule,DateTime through)
        => Repository.LaterMembersAsync(branch,schedule,through);
}

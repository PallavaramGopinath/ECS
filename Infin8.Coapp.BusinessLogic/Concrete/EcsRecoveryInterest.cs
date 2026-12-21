using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using static Infin8.Coapp.BusinessLogic.EcsDailyLoanInterest;

namespace Infin8.Coapp.BusinessLogic;

public sealed record RecoveryPortion(EcsInterestEvent Original,decimal Unpaid);

public static class EcsRecoveryInterest
{
    // A receipt dated on the due day must not create a credit at any later day,
    // including where another payment subsequently restored a positive balance.
    public static decimal DebtorCap(decimal remaining,DateTime effective,IEnumerable<DebtorMovement> movements)
    {
        if (remaining<0 || remaining!=decimal.Round(remaining,2)) throw new EcsRecoveryException("Invalid debtor request.");
        var balance=movements.Where(x=>x.Date.Date<=effective.Date).Sum(x=>x.Net);
        var least=balance;
        foreach(var g in movements.Where(x=>x.Date.Date>effective.Date).GroupBy(x=>x.Date.Date).OrderBy(g=>g.Key))
        {
            balance+=g.Sum(x=>x.Net);
            least=Math.Min(least,balance);
        }
        return Math.Min(remaining,decimal.Floor(Math.Max(0,least)*100m)/100m);
    }

    public static DateOnly Effective(DateOnly due,DateTime? sanction,IEnumerable<Loan_Trn> rows,DateOnly businessDay)
    {
        var effective=rows.Where(t=>t.Trn_Status!="A" || t.Disb_Amt!=0 || t.PrlColl_Amt!=0 || t.IntColl_Amt!=0 || t.PIColl_Amt!=0)
            .Select(t=>DateOnly.FromDateTime(t.Trn_Date)).Append(due).Append(sanction.HasValue ?
                DateOnly.FromDateTime(sanction.Value) : due).Max();
        if (effective>businessDay) throw new EcsRecoveryException("Recovery cannot precede the effective receipt date.");
        return effective;
    }

    public static decimal Actual(Ecs41Projection projection,IEnumerable<EcsInterestEvent> history)
    {
        var events=history.Where(e=>e.Stream_Id==projection.Stream_Id && e.BrCode==projection.BrCode).ToList();
        var corrections=events.Where(e=>e.Kind=="correction").ToLookup(e=>e.Corrects);
        decimal total=0;
        foreach(var e in events.Where(e=>e.Kind=="earning" && e.Period_End>projection.Period_Start &&
            e.Period_Start<projection.Due_Date && e.Due_Date<=projection.Due_Date))
        {
            if (e.Period_Start<projection.Period_Start || e.Period_End>projection.Due_Date)
                throw new EcsRecoveryException("Reconcile interest across the projected period boundary.");
            var net=e.Amount+corrections[e.Event_Id].Sum(c=>c.Amount);
            if (net<0) throw new EcsRecoveryException("Negative adjusted interest.");
            total+=net;
        }
        return total;
    }

    public static List<RecoveryPortion> Eligible(IEnumerable<EcsInterestEvent> history,
        IEnumerable<EcsInterestAllocation> allocations,EcsDailyLoanInterestHandler.LoanPlan plan,
        long stream,DateOnly day,DateOnly receipt)
    {
        var past=history.Where(e=>e.Stream_Id==stream && e.BusinessDate<=day).ToList();
        var periods=Periods(past,allocations.Where(a=>a.Stream_Id==stream),day);
        var sources=past.Where(e=>e.Kind is "earning" or "opening").Zip(periods,(e,p)=>new RecoveryPortion(e,p.Unpaid))
            .Concat(plan.Events.Where(e=>e.Stream_Id==stream && e.Kind=="earning").Select(e=>new RecoveryPortion(e,e.Amount)));
        return sources.Where(p=>p.Original.Period_End<=receipt && p.Original.Due_Date<=receipt)
            .Select(p=>p with {Unpaid=p.Unpaid-plan.Settlements.Where(s=>s.Event==p.Original).Sum(s=>s.Allocation.Amount)})
            .Where(p=>p.Unpaid>0).OrderBy(p=>p.Original.Due_Date).ThenBy(p=>p.Original.Period_Start).ToList();
    }

    public static void ReviseLoan(Mem_Demand line,decimal outstanding,DateOnly due,List<RecoveryPortion> portions)
    {
        decimal Sum(string head,bool current)=>portions.Where(p=>p.Original.Head==head &&
            (p.Original.Due_Date>=due)==current).Sum(p=>p.Unpaid);
        var arrear=Math.Min((decimal)line.Loan_Prl_Arrear,Math.Max(0,outstanding));
        line.Loan_Prl_Arrear2=(double)arrear;
        line.Loan_Prl_Current2=(double)Math.Min((decimal)line.Loan_Prl_Current,Math.Max(0,outstanding-arrear));
        line.Loan_Int_Arrear2=(double)Sum(Ordinary,false);
        line.Loan_Int_Current2=(double)Sum(Ordinary,true);
        line.Loan_PI_Arrear2=(double)Sum(Penal,false);
        line.Loan_PI_Current2=(double)Sum(Penal,true);
        line.Total_Demand2=line.Loan_Total2=Math.Round(line.Loan_Prl_Arrear2+line.Loan_Prl_Current2+
            line.Loan_Int_Arrear2+line.Loan_Int_Current2+line.Loan_PI_Arrear2+line.Loan_PI_Current2,2,MidpointRounding.AwayFromZero);
    }

    public static IEnumerable<EcsInterestAllocation> Allocate(Loan_Trn row,List<RecoveryPortion> portions)
    {
        foreach(var head in new[]{Ordinary,Penal})
        {
            var left=(decimal)(head==Ordinary ? row.IntColl_Amt : row.PIColl_Amt);
            foreach(var p in portions.Where(p=>p.Original.Head==head))
            {
                if (left==0) break;
                var e=p.Original;
                var amount=Math.Min(left,p.Unpaid);
                yield return new() { BrCode=e.BrCode,Stream_Id=e.Stream_Id,Event_Id=e.Event_Id,Kind="settlement",
                    Period_Start=e.Period_Start,Period_End=e.Period_End,Effective_Date=DateOnly.FromDateTime(row.Trn_Date),
                    Due_Date=e.Due_Date!.Value,Destination_Type="loan_trn",Destination_Id=row.Trn_Id,
                    Amount=amount,Usr_Id=row.Usr_Id };
                left-=amount;
            }
            if (left!=0) throw new EcsRecoveryException($"Unallocated {head} collection for loan {row.Loan_Id}.");
        }
    }

    // Compare the exact loan products with and without this backdated receipt.
    // Even a sub-rupee difference affects the subsequent rounding carry.
    public static void CheckBackdate(LoanInterestTerms terms,IReadOnlyList<Loan_Trn> rows,IReadOnlyList<Loan_Roi> rates,
        Loan_Trn receipt,DateOnly end,List<RecoveryPortion> portions)
    {
        var start=DateOnly.FromDateTime(receipt.Trn_Date);
        if (end<=start || receipt.PrlColl_Amt==0 && (terms.PenalApplication!=3 || receipt.IntColl_Amt==0)) return;
        var updated=rows.Append(receipt).ToList();
        var remaining=(decimal)receipt.IntColl_Amt;
        var paid=new List<(DateOnly Overdue,decimal Amount)>();
        foreach(var p in portions.Where(p=>p.Original.Head==Ordinary))
        {
            var amount=Math.Min(remaining,p.Unpaid);
            paid.Add((p.Original.Overdue_Date!.Value,amount));
            remaining-=amount;
        }
        foreach(var head in new[]{Ordinary,Penal})
        {
            if (head==Penal && !EcsInterestCalculator.PenalApplies(terms.PenalApplication)) continue;
            var before=Calculate(terms,head,start,end,0,0,rows,rates,_=>0);
            var after=Calculate(terms,head,start,end,0,0,updated,rates,_=>0);
            decimal delta=(before.LastOrDefault()?.Product??0)-(after.LastOrDefault()?.Product??0);
            if (head==Penal && terms.PenalApplication==3)
                delta+=before.Sum(s=>s.Rate*paid.Where(p=>p.Overdue<=s.Start).Sum(p=>p.Amount));
            if (delta!=0) throw new EcsRecoveryException($"Loan {receipt.Loan_Id} requires an authorised {head} correction from {start} (exact change {-delta/36500m}).");
        }
    }
}

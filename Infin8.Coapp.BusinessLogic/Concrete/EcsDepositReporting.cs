using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using static Infin8.Coapp.BusinessLogic.EcsDailyDepositInterest;

namespace Infin8.Coapp.BusinessLogic;

public sealed partial class EcsDepositInterestHandler
{
    // Monthly default assessments are receivables. Never offset them against deposit earnings.
    public static InterestBalance? AssessedPenalty(string product,decimal member,decimal id,DateTime day,
        IEnumerable<(DateTime Posted, DateTime? Due, decimal Assessed, decimal Received)> movements)
    {
        var end=day.Date.AddDays(1);
        var start=April(DateOnly.FromDateTime(day)).ToDateTime(TimeOnly.MinValue);
        var rows=movements.Where(t=>t.Posted<end && (t.Assessed!=0 || t.Received!=0)).ToList();
        if(rows.Count==0) return null;
        var period=rows.Where(t=>t.Posted>=start).ToList();
        var closing=rows.Sum(t=>t.Assessed-t.Received);
        if(period.Count==0 && closing==0) return null;
        var unreleased=rows.Where(t=>t.Due>=end).Sum(t=>t.Assessed);
        return new(product,id,member,"penal",rows.Where(t=>t.Posted<start).Sum(t=>t.Assessed-t.Received),
            period.Sum(t=>Math.Max(0,t.Assessed)),period.Sum(t=>Math.Min(0,t.Assessed)),period.Sum(t=>t.Received),
            closing,closing-unreleased,unreleased);
    }

    // Use verified movements for the financial year, including accounts settled before March.
    // Opening events describe the imported balance and must never be added to ledger earnings.
    private async Task<DepositSchedule> DailyScheduleAsync(string branch,DateTime day,DateTime through,
        DepositBook book,decimal? year=null,decimal? term=null,decimal? member=null)
    {
        var asOf=DateOnly.FromDateTime(day);
        var effective=DateOnly.FromDateTime(through);
        var start=April(effective).ToDateTime(TimeOnly.MinValue);
        var streams=(await Repository.StreamsAsync(branch,member)).Where(c=>c.Opening_Date<=asOf &&
            (term==null || c.Product!="D" && c.Account_Id==term)).ToDictionary(c=>(c.Product,c.Member_Id,c.Account_Id));
        var events=(await Repository.EventsAsync(branch,streams.Values.Select(c=>c.Stream_Id).ToArray(),asOf))
            .ToLookup(e=>e.Stream_Id);
        List<InterestBalance> penalties=[];
        List<DepositInterestLine> lines=[];
        List<MemberInterestSnapshot> members=[];
        foreach(var m in book.Accounts.OrderBy(x=>x.TD_Id))
        {
            var rows=book.Rows[m.TD_Id].ToList();
            if(rows.Count==0) continue;
            if(book.Schemes.GetValueOrDefault(m.TDScheme_Id)?.TDSchemeType=="R" &&
                AssessedPenalty("RD",m.Mem_Id,m.TD_Id,day,rows.Select(t=>(t.Trn_Date,t.PenalAppliedDate,
                    (decimal)t.PenalCalculatedAmount,(decimal)t.PenalReceivedAmount))) is { } penalty)
                penalties.Add(penalty);
            var period=rows.Where(t=>t.Trn_Date>=start).ToList();
            var unpaid=rows.Sum(t=>(decimal)t.InterestCalculatedAmount-(decimal)t.InterestPaidAmount);
            bool closed=rows.Sum(t=>(decimal)t.DepositReceiptAmount-(decimal)t.DepositPaidAmount)<=0;
            if(closed && unpaid==0 && !period.Any(t=>t.InterestCalculatedAmount!=0 || t.InterestPaidAmount!=0)) continue;
            if(!book.Schemes.TryGetValue(m.TDScheme_Id,out var scheme))
                throw new EcsRecoveryException($"Missing scheme for deposit {m.TD_Id}.");
            if(scheme.TDSchemeType is not ("F" or "R" or "C")) continue;
            var product=Product(scheme.TDSchemeType);
            var c=streams.GetValueOrDefault((product,m.Mem_Id,m.TD_Id));
            var line=DailyLine(new Account(book,m,scheme,day),rows,through);
            if(closed && unpaid==0) line=line with { Payable=0,Unreleased=0 };
            else if(closed) line=line with { Warning=$"Review closed deposit {m.TD_Id} · unpaid {unpaid}" };
            if(c!=null)
            {
                var history=events[c.Stream_Id];
                var paid=rows.Where(t=>DateOnly.FromDateTime(t.Trn_Date)>=c.Opening_Date).Sum(t=>(decimal)t.InterestPaidAmount);
                var expected=c.Opening_Unpaid+history.Where(e=>e.Kind!="opening").Sum(e=>e.Amount)-paid;
                var positive=history.Where(e=>e.Kind=="correction" && e.BusinessDate>=April(effective) && e.Amount>0).Sum(e=>e.Amount);
                line=line with { PeriodEarnings=line.PeriodEarnings-positive, Adjustments=line.Adjustments+positive };
                if(expected!=unpaid || c.Reconciled_By==null)
                    line=line with { Warning=$"Review {product} {m.TD_Id} · events {expected}, ledger {unpaid}" };
            }
            else if(!closed || unpaid!=0 || period.Any(t=>DateOnly.FromDateTime(t.Trn_Date)>=book.Cutover))
                line=line with { Warning=$"Missing coverage for {product} {m.TD_Id}" };
            lines.Add(line);
        }
        if(term==null)
        {
            var deposits=await Repository.MembersAsync(branch,day,member,includePenalties:true);
            var rules=await Repository.ActiveRulesAsync(branch,asOf);
            foreach(var group in deposits.Rows.GroupBy(t=>(t.Mem_Id,t.Deposit_Id)).OrderBy(g=>g.Key.Mem_Id).ThenBy(g=>g.Key.Deposit_Id))
            {
                var (owner,id)=group.Key;
                if(AssessedPenalty("D",owner,id,day,group.Select(t=>(t.Trn_Date,t.Due_Date,
                    (decimal)t.Penal_Interest_Calculated_Amount,(decimal)t.Penal_Interest_Received_Amount))) is { } penalty)
                    penalties.Add(penalty);
                var period=group.Where(t=>t.Trn_Date>=start).ToList();
                var closing=group.Sum(t=>(decimal)t.Interest_Calculated_Amount-(decimal)t.Interest_Paid_Amount);
                var active=group.Sum(t=>(decimal)t.Receipt_Amount-(decimal)t.Paid_Amount)!=0;
                var c=streams.GetValueOrDefault(("D",owner,id));
                if(rules.MemberExempt(branch,owner,id,asOf,effective,group,deposits.Rates[id],c!=null)) continue;
                if(closing==0 && !period.Any(t=>t.Interest_Calculated_Amount!=0 || t.Interest_Paid_Amount!=0)
                    && (!active || c==null)) continue;
                decimal due=0,unreleased=0,positive=0;
                if(c!=null)
                {
                    var paid=group.Where(t=>DateOnly.FromDateTime(t.Trn_Date)>=c.Opening_Date).Sum(t=>(decimal)t.Interest_Paid_Amount);
                    var history=events[c.Stream_Id];
                    positive=history.Where(e=>e.Kind=="correction" && e.BusinessDate>=April(effective) && e.Amount>0).Sum(e=>e.Amount);
                    if(active || closing!=0)
                    {
                        var pos=MemberPosition(c,history,effective,paid,[],false);
                        due=pos.Due;
                        unreleased=pos.Unreleased;
                    }
                    else if(c.Opening_Unpaid+history.Where(e=>e.Kind!="opening").Sum(e=>e.Amount)!=paid)
                        throw new EcsRecoveryException($"Review settled deposit {owner}/{id}.");
                }
                else if(active || closing!=0 || period.Any(t=>DateOnly.FromDateTime(t.Trn_Date)>=book.Cutover))
                    throw new EcsRecoveryException($"Missing deposit coverage for {owner}/{id}.");
                members.Add(new(owner,id,group.Where(t=>t.Trn_Date<start)
                    .Sum(t=>(decimal)t.Interest_Calculated_Amount-(decimal)t.Interest_Paid_Amount),
                    period.Sum(t=>Math.Max(0,(decimal)t.Interest_Calculated_Amount))-positive,
                    period.Sum(t=>Math.Min(0,(decimal)t.Interest_Calculated_Amount))+positive,
                    period.Sum(t=>(decimal)t.Interest_Paid_Amount),closing,due,unreleased));
            }
        }
        return new(day,through,year??0,year.HasValue,lines) { MemberDeposits=members,Penalties=penalties };
    }

    public async Task<List<InterestBalance>> DepositEnquiryAsync(string branch, DateTime date, decimal? term, decimal? member)
    {
        var day=date.Date;
        if(await Repository.CutoverAsync(branch,DateOnly.FromDateTime(day))==null || !await IsEcs(branch)) return [];
        var saved=await Repository.SnapshotAsync(branch,day);
        if(saved!=null)
        {
            var schedule=System.Text.Json.JsonSerializer.Deserialize<DepositSchedule>(saved)!;
            return schedule.Balances().Concat(schedule.Penalties ?? [])
                .Where(x=>term!=null ? x.Product!="D" && x.Account==term : x.Product=="D" && x.Member==member).ToList();
        }
        var book=await Repository.ReadAsync(branch,day,term.HasValue ? [term.Value] : [],historical:true);
        var result=await DailyScheduleAsync(branch,day,day,book,term:term,member:member);
        return result.Balances().Concat(result.Penalties ?? []).ToList();
    }
}

using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using static Infin8.Coapp.BusinessLogic.EcsDailyLoanInterest;
using static Infin8.Coapp.BusinessLogic.EcsDailyDepositInterest;

namespace Infin8.Coapp.BusinessLogic;

public sealed record ShadowWindow(string Name,DateOnly? Day,DateOnly? Start,DateOnly? Exclusive)
{
    public int Loans { get; set; }
    public int PenalHeads { get; set; }
    public int TermAccounts { get; set; }
    public int MemberAccounts { get; set; }
    public decimal Ordinary { get; set; }
    public decimal PenalAmount { get; set; }
    public decimal Payable { get; set; }
    public HistoricalDemandControl? Historical { get; set; }
    public decimal? SalaryControl=>Historical is { Issues.Count: 0 } h ? h.Salary : null;
    public List<string> Issues { get; }=[];
    public bool Matched=>Day.HasValue && Issues.Count==0 && Loans+TermAccounts+MemberAccounts>0;
}

public sealed partial class EcsCutoverHandler
{
    // Sample completed dates only. A missing day is never interpreted as a holiday.
    public static List<ShadowWindow> SelectWindows(IEnumerable<Business_Day> calendar)
    {
        var days=calendar.Where(d=>!d.Calendar_Delete).OrderBy(d=>d.Calendar_Date).ToList();
        bool Last(Business_Day d)
        {
            var date=d.Calendar_Date;
            var rest=days.Where(t=>t.Calendar_Date>date && t.Calendar_Date.Year==date.Year &&
                t.Calendar_Date.Month==date.Month).ToList();
            return rest.Count==DateTime.DaysInMonth(date.Year,date.Month)-date.Day &&
                rest.Select((x,i)=>x.Calendar_Date==date.AddDays(i+1) && x.Calendar_Status=="H").All(x=>x);
        }
        var closed=days.Where(d=>d.Calendar_Status=="E").ToList();
        var march=closed.LastOrDefault(d=>d.Calendar_Date.Month==3 && Last(d));
        var april=closed.FirstOrDefault(d=>d.Calendar_Date.Month==4 && (march==null || d.Calendar_Date.Year==march.Calendar_Date.Year));
        var ordinary=closed.LastOrDefault(d=>d.Calendar_Date.Month!=3 && d!=april && days.Any(x=>
            x.Calendar_Date>d.Calendar_Date && x.Calendar_Date.Year==d.Calendar_Date.Year &&
            x.Calendar_Date.Month==d.Calendar_Date.Month && x.Calendar_Status is "E" or "B" or "N"));
        var month=closed.LastOrDefault(d=>d.Calendar_Date.Month!=3 && Last(d));
        List<ShadowWindow> windows=[];
        foreach(var (name,row) in new[]{("ordinary",ordinary),("month",month),("March",march),("April",april)})
        {
            if(row==null)
            {
                var missing=new ShadowWindow(name,null,null,null);
                missing.Issues.Add("No completed representative date.");
                windows.Add(missing);
                continue;
            }
            var day=Date(row.Calendar_Date);
            var prior=closed.LastOrDefault(d=>d.Calendar_Date<row.Calendar_Date);
            var start=prior==null ? day : ExclusiveEnd(Date(prior.Calendar_Date),Last(prior));
            var window=new ShadowWindow(name,day,start,ExclusiveEnd(day,Last(row)));
            if(days.Count(d=>d.Calendar_Date==row.Calendar_Date)!=1 || start>day ||
                days.Count(d=>Date(d.Calendar_Date)>=start && Date(d.Calendar_Date)<day && d.Calendar_Status=="H")!=day.DayNumber-start.DayNumber)
                window.Issues.Add("Calendar gap or duplicate date.");
            if(name=="April" && (march==null || start!=new DateOnly(day.Year,4,1) || march.Yr_Id==row.Yr_Id))
                window.Issues.Add("Missing March to April handover.");
            windows.Add(window);
        }
        return windows;
    }

    private async Task<List<ShadowWindow>> WindowsAsync(string branch,CutoverInventory inv,EcsProductRules rules)
    {
        var windows=SelectWindows(inv.Calendar);
        var masters=await work.EcsDemand.GetLiveMastersAsync(branch,int.MaxValue);
        foreach(var w in windows.Where(w=>w.Day.HasValue))
        {
            var day=w.Day!.Value;
            var date=day.ToDateTime(TimeOnly.MinValue);
            var start=w.Start!.Value;
            var end=w.Exclusive!.Value;
            DailyLoanBook book;
            try { book=await work.DailyLoanInterest.ReadAsync(branch,day,end.AddDays(-1),historical:true,rehearsal:rules); }
            catch(Exception e) when(Invalid(e)) { w.Issues.Add(e.Message); continue; }
            foreach(var account in book.Accounts)
            {
                var loan=account.Loan;
                var rows=book.Rows[loan.Loan_Id].ToList();
                if(!rows.Any(t=>t.Disb_Amt>0) || account.NoInterest) continue;
                try
                {
                    var terms=EcsDailyLoanInterestHandler.Terms(account);
                    var rates=book.Rates[loan.Loan_Id].ToList();
                    // Isolated diagnostic interval, not an inferred cumulative opening.
                    var stop=terms.StopExclusive is DateOnly limit && limit<end ? limit : end;
                    if(stop<=start) continue;
                    if(!account.OrdinaryExempt)
                    {
                        var steps=Calculate(terms,Ordinary,start,end,0,0,rows,rates,_=>0);
                        var legacy=EcsInterestCalculator.Calculate(EcsAccrualHead.Interest,terms.InterestApplication,
                            rows.Select(t=>new EcsTrnDelta(t.Trn_Date,t.Disb_Amt,t.Prl_Dem,t.PrlColl_Amt,t.IntCalc_Amt,t.IntColl_Amt)).ToList(),
                            rates.Select(r=>new EcsRateEvent(r.Roi_Wef,r.Roi,r.Pi)).ToList(),loan.Roi,loan.Pi,
                            start.ToDateTime(TimeOnly.MinValue),stop.ToDateTime(TimeOnly.MinValue));
                        var amount=steps.Sum(s=>s.Amount);
                        w.Ordinary+=amount;
                        w.Loans++;
                        if(amount!=(decimal)legacy.Amount) w.Issues.Add($"Loan {loan.Loan_Id} ordinary {amount} vs legacy {legacy.Amount}.");
                    }
                    if(terms.PenalApplication==3)
                        w.Issues.Add($"Loan {loan.Loan_Id} requires historical overdue interest allocations.");
                    if(terms.PenalApplication!=2) continue;
                    decimal product=0;
                    for(var d=start;d<stop;d=d.AddDays(1))
                    {
                        var active=rows.Where(t=>Date(t.Trn_Date)<=d).ToList();
                        var demanded=active.Where(t=>Date(t.Due_Date??t.Trn_Date).AddDays(terms.GraceDays)<d).Sum(t=>(decimal)t.Prl_Dem);
                        var rate=(decimal)(rates.LastOrDefault(r=>Date(r.Roi_Wef)<=d)?.Pi??loan.Pi);
                        product+=Math.Max(0,demanded-active.Sum(t=>(decimal)t.PrlColl_Amt))*rate;
                    }
                    var pi=Calculate(terms,Penal,start,end,0,0,rows,rates,_=>0).Sum(s=>s.Amount);
                    w.PenalAmount+=pi;
                    w.PenalHeads++;
                    if(pi!=decimal.Round(product/36500m,0,MidpointRounding.AwayFromZero))
                        w.Issues.Add($"Loan {loan.Loan_Id} penal mismatch.");
                }
                catch(Exception e) when(Invalid(e)) { w.Issues.Add($"Loan {loan.Loan_Id} {e.Message}"); }
            }

            var bookTd=await work.DepositInterest.ReadAsync(branch,date,historical:true);
            var bands=await work.EcsRdReceipt.GetPenalTemplatesAsync(bookTd.Accounts.Select(m=>(decimal)m.TDScheme_Id),branch);
            foreach(var m in bookTd.Accounts)
            {
                var rows=bookTd.Rows[m.TD_Id];
                if(rows.Sum(t=>(decimal)t.DepositReceiptAmount-(decimal)t.DepositPaidAmount)<=0) continue;
                try
                {
                    var type=bookTd.Schemes[m.TDScheme_Id].TDSchemeType!;
                    var method=bookTd.Rules.GetValueOrDefault(m.TD_Id)?.Method;
                    if(type is not ("R" or "C" or "F") || method=="review" || method==null && type!="R" && m.CompoundFrequency==1)
                        throw new InvalidOperationException("Review deposit method.");
                    var value=Date(m.ValueDate);
                    var c=new EcsInterestCoverage { First_Uncovered=value,Anchor_Date=value };
                    var before=Term(m,type,method=="legacy",rows,c,start,bands).Sum(x=>x.Amount);
                    var full=Term(m,type,method=="legacy",rows,c,end,bands).Sum(x=>x.Amount);
                    c.Posted_Target=before;
                    c.First_Uncovered=start>value ? start : value;
                    var delta=Term(m,type,method=="legacy",rows,c,end,bands).Sum(x=>x.Amount);
                    if(full!=before+delta) w.Issues.Add($"Term {m.TD_Id} split period mismatch.");
                    w.Payable+=delta;
                    w.TermAccounts++;
                }
                catch(Exception e) when(Invalid(e)) { w.Issues.Add($"Term {m.TD_Id} {e.Message}"); }
            }
            var members=await work.DepositInterest.MembersAsync(branch,date);
            var streams=inv.Streams.Where(c=>c.Product=="D" && c.Head==Ordinary)
                .GroupBy(c=>(c.Member_Id,c.Account_Id)).Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
            foreach(var group in members.Rows.GroupBy(t=>(t.Mem_Id,t.Deposit_Id)))
            {
                var (member,id)=group.Key;
                var unpaid=group.Sum(t=>(decimal)t.Interest_Calculated_Amount-(decimal)t.Interest_Paid_Amount);
                if(group.Sum(t=>(decimal)t.Receipt_Amount-(decimal)t.Paid_Amount)==0 && unpaid==0) continue;
                try
                {
                    var scheme=members.Schemes[id];
                    if(rules.MemberExempt(branch,member,id,start,end.AddDays(-1),group,members.Rates[id],
                        streams.ContainsKey((member,id)))) continue;
                    if(!streams.TryGetValue((member,id),out var c) || c.Reconciled_By==null || c.First_Uncovered>start)
                        throw new InvalidOperationException("Missing historical rule or anchor.");
                    var rule=MemberDepositRule.Read(c,scheme.Interest_Calculation_Period);
                    var prior=Member(rule,c,group,members.Rates[id],start).Sum(s=>s.Amount);
                    var full=Member(rule,c,group,members.Rates[id],end).Sum(s=>s.Amount);
                    w.Payable+=full-prior;
                    w.MemberAccounts++;
                }
                catch(Exception e) when(Invalid(e)) { w.Issues.Add($"Member {member}/{id} {e.Message}"); }
            }
            if(w.Name is "month" or "March")
            {
                var from=end.ToDateTime(TimeOnly.MinValue);
                var issued=masters.Where(x=>x.IsDemandUpdated && x.DemandDate>=from && x.DemandDate<from.AddMonths(1)).ToList();
                if(issued.Count!=1) w.Issues.Add("Missing or ambiguous posted demand control.");
                else
                {
                    var lines=await work.EcsDemand.GetLinesAsync(issued[0].Demand_Id,branch,false);
                    try
                    {
                        if(lines.Count==0) throw new InvalidOperationException("Missing demand lines.");
                        var links=lines.Where(l=>l.Total_Collection>0).Select(l=>l.Voc_Id).Distinct().ToArray();
                        var vouchers=await work.FinalDemand.VoucherControlsAsync(branch,links);
                        w.Historical=EcsDemandHandler.CompareHistorical(branch,issued[0],lines,vouchers);
                        w.Issues.AddRange(w.Historical.Issues);
                    }
                    catch(InvalidOperationException e) { w.Issues.Add(e.Message); }
                }
            }
            if(w.Name=="March" && !inv.Schedules.Any(s=>s.BusinessDate==date))
                w.Issues.Add("No archived annual schedule for comparison.");
        }
        return windows;
    }
}

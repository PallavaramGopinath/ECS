using System.Globalization;
using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Utility;
using static Infin8.Coapp.BusinessLogic.EcsDailyLoanInterest;

namespace Infin8.Coapp.BusinessLogic;

public partial class EcsDemandHandler
{
    private async Task<EcsDemandResultVM> ChangeStopAsync(EcsUserContextVM ctx,Func<Task<EcsDemandResultVM>> change)
    {
        _unitOfWork.BeginTransaction();
        try
        {
            await _unitOfWork.FinalDemand.LockWriterAsync(ctx.BrCode,ctx.CurrentDate,ctx.YrId);
            var result=await change();
            if (result.Success) _unitOfWork.CommitTransaction();
            else _unitOfWork.RollBack();
            return result;
        }
        catch
        {
            _unitOfWork.RollBack();
            throw;
        }
    }

    private async Task<bool> AutomaticAsync(string branch,DateTime date) =>
        await _unitOfWork.DepositInterest.CutoverAsync(branch,DateOnly.FromDateTime(date)) != null;

    // Match PostgreSQL's round-trip decimal check. Never round a saved request to fit.
    private static decimal Money(double value)
    {
        if (!double.IsFinite(value) || !decimal.TryParse(value.ToString("R",CultureInfo.InvariantCulture),
            NumberStyles.Float,CultureInfo.InvariantCulture,out var amount) || amount<0 ||
            decimal.Round(amount,2)!=amount || (double)amount!=value)
            throw new InvalidOperationException($"Invalid demand amount {value:R}.");
        return amount;
    }

    public static double Unrecorded(double target,decimal posted) =>
        posted<0 ? throw new InvalidOperationException("Negative prior demand.") : (double)Math.Max(0,Money(target)-posted);

    public static List<Mem_Demand> Sundry(IEnumerable<Mem_Demand> source, bool legacy=false)
    {
        HashSet<(decimal,decimal)> keys=[];
        List<Mem_Demand> result=[];
        foreach (var line in source.Where(l=>l.Demand_Type=="S" && l.Is_Active))
        {
            var amount=Money(line.Debtor_Total);
            if (!keys.Add((line.Mem_Id,line.Debtor_Led_Id)) || line.Debtor_Led_Id<=0 ||
                Money(line.Debtor_Current)+Money(line.Debtor_Arrear)!=amount || Money(line.Total_Demand)!=amount ||
                !legacy && line.Ecs41_Debtor_Total!=amount)
                throw new InvalidOperationException($"Reconcile preliminary debtor {line.Mem_Id}/{line.Debtor_Led_Id}.");
            if (amount>0) result.Add(line);
        }
        return result;
    }

    public static EcsLoanDemandFigures Figures(EcsDemandLoan input,DateOnly due,
        IReadOnlyList<LoanInterestPeriod> ordinary,IReadOnlyList<LoanInterestPeriod> penal)
    {
        decimal Arrear(IReadOnlyList<LoanInterestPeriod> periods)=>periods.Where(p=>p.Due<due).Sum(p=>p.Unpaid);
        decimal Current(IReadOnlyList<LoanInterestPeriod> periods)=>periods.Where(p=>p.Due==due).Sum(p=>p.Unpaid);
        var issued=input.Trns.Sum(t=>(decimal)t.Disb);
        var demanded=input.Trns.Sum(t=>(decimal)t.PrlDem);
        var paid=input.Trns.Sum(t=>(decimal)t.PrlColl);
        var outstanding=Math.Max(0,issued-paid);
        var arrear=Math.Clamp(demanded-paid,0,outstanding);
        var full=ordinary.Where(p=>p.Due==due).Sum(p=>p.Earned);
        var principal=EcsDemandCalculator.PrincipalCurrent(input,due.ToDateTime(TimeOnly.MinValue),
            (double)issued,(double)demanded,(double)paid,(double)full);
        return new((double)outstanding,(double)arrear,(double)Arrear(ordinary),(double)Arrear(penal),
            principal,(double)Current(ordinary),(double)Current(penal));
    }

    private static EcsLoanDemandFigures DailyFigures(EcsDemandLoan input,DailyLoanAccount account,DailyLoanBook book,
        DateOnly day,DateOnly due,DateOnly cutover,decimal user,decimal year,Build build,bool final)
    {
        var id=input.LoanId;
        var branch=account.Loan.BrCode!;
        var streams=book.Coverage[id].ToDictionary(c=>c.Head);
        var cutoff=ExclusiveEnd(day,true);
        if(account.NoInterest) return Figures(input,due,[],[]);
        if (!final && account.CollectionRule==null && streams.Count==0 && !account.Loan.Loan_Oe &&
            book.Rows[id].FirstOrDefault(t=>t.Disb_Amt>0) is { Trn_Status:"I",TrnTr_Oe:false } issue &&
            DateOnly.FromDateTime(issue.Disb_Date ?? issue.Trn_Date)==day)
        {
            // A same-day issue has no saved coverage until the first Day End.
            foreach (var head in new[]{Ordinary,Penal}.Where(h=>h==Ordinary ? !account.OrdinaryExempt : !account.PenalExempt))
                streams[head]=new() { BrCode=branch,Product="LOAN",Member_Id=account.Loan.Mem_Id,
                    Account_Id=id,Head=head,Direction="receivable",First_Uncovered=day,Opening_Date=day,
                    Anchor_Date=day,Reconciled_By=user,Inputs=JsonSerializer.Serialize(new {issue.Trn_Id}) };
        }
        if (!account.OrdinaryExempt && !streams.ContainsKey(Ordinary) || !account.PenalExempt && EcsInterestCalculator.PenalApplies(input.PIApplication) && !streams.ContainsKey(Penal)
            || streams.Values.Any(c=>c.Reconciled_By==null || c.Direction!="receivable"))
            throw new InvalidOperationException($"Check loan {id} interest coverage.");
        var terms=EcsDailyLoanInterestHandler.Terms(account,streams.GetValueOrDefault(Ordinary));
        if (final && streams.Values.Any(c=>!(account.CollectionRule!=null && c.Head==Penal) && c.First_Uncovered!=(terms.StopExclusive is { } stop && stop<cutoff
            ? DateOnly.FromDayNumber(Math.Max(stop.DayNumber,c.Opening_Date.DayNumber)) : cutoff)))
            throw new InvalidOperationException($"Incomplete closing coverage for loan {id}.");
        // Reuse the receipt-aware planner without staging its projected earnings.
        var plan=EcsDailyLoanInterestHandler.Plan(account,book,streams,day,due,
            new DtoDayProcess { BrCode=branch,Created_By=user,YrId=year,ProcessDate=day.ToDateTime(TimeOnly.MinValue) },cutover,projectionStart:cutoff);
        List<LoanInterestPeriod> Head(string head)
        {
            if (!streams.TryGetValue(head,out var c)) return [];
            var events=book.Events[c.Stream_Id].ToList();
            var periods=Periods(events,book.Allocations[c.Stream_Id],day);
            var result=new List<LoanInterestPeriod>();
            foreach (var (e,p) in events.Where(e=>e.Kind is "opening" or "earning").Zip(periods))
            {
                var net=p with { Settled=p.Settled+plan.Settlements.Where(s=>s.Event==e).Sum(s=>s.Allocation.Amount) };
                result.Add(net);
                // Older unpaid portions already demanded retain their original allocation.
                if (final && net.Unpaid>0 && p.Due<=due)
                    build.Allocations.Add(new() { BrCode=branch,Stream_Id=c.Stream_Id,Event_Id=e.Event_Id,Kind="demand",
                        Period_Start=e.Period_Start,Period_End=e.Period_End,Effective_Date=due,Due_Date=p.Due,
                        Destination_Type="mem_demand",Destination_Id=id,Amount=net.Unpaid,Usr_Id=user });
            }
            var future=plan.Events.Where(e=>e.Head==head && e.Due_Date<=due).ToList();
            foreach (var e in future)
                result.Add(new(e.Due_Date!.Value,e.Overdue_Date!.Value,e.Amount,
                    plan.Settlements.Where(s=>s.Event==e).Sum(s=>s.Allocation.Amount)));
            if (!final && due>cutoff)
                build.SalaryEstimates[id]=build.SalaryEstimates.GetValueOrDefault(id)+
                    future.Where(e=>e.Period_Start>=cutoff).Sum(e=>e.Amount);
            if (final && due>cutoff && future.Count>0)
                build.Projections.Add(new() { BrCode=branch,Detail_Id=id,Stream_Id=c.Stream_Id,Period_Start=cutoff,
                    Due_Date=due,Estimate=future.Sum(e=>e.Amount),Assumptions=JsonSerializer.Serialize(new
                    { day,head,c.Posted_Target,c.Exact_Accumulated,segments=future.Select(e=>new {e.Period_Start,e.Period_End,e.Inputs}) }) });
            return result;
        }
        return Figures(input,due,Head(Ordinary),Head(Penal));
    }

    public static (decimal Gross,decimal Excluded,decimal Salary) Totals(IEnumerable<Mem_Demand> lines)
    {
        decimal gross=0,excluded=0;
        foreach(var l in lines)
        {
            decimal total=l.Demand_Type switch
            {
                "L"=>Money(l.Loan_Prl_Current)+Money(l.Loan_Prl_Arrear)+Money(l.Loan_Int_Current)+Money(l.Loan_Int_Arrear)
                    +Money(l.Loan_PI_Current)+Money(l.Loan_PI_Arrear),
                "D"=>Money(l.Deposit_Current)+Money(l.Deposit_Arrear)+Money(l.Deposit_PI_Current)+Money(l.Deposit_PI_Arrear),
                "R"=>Money(l.RD_Demand)+Money(l.RD_PI_Calc)+Money(l.RD_PI_Arrear),
                "S"=>Money(l.Debtor_Current)+Money(l.Debtor_Arrear),
                _=>throw new InvalidOperationException($"Unknown demand type {l.Demand_Type}.")
            };
            if (total<=0 || total!=Money(l.Total_Demand))
                throw new InvalidOperationException($"Demand components disagree for member {l.Mem_Id}, {l.Demand_Type}.");
            gross+=total;
            if (l.Stop_Demand) excluded+=total;
        }
        return (gross,excluded,gross-excluded);
    }

    private async Task<string> FinaliseAsync(DateTime day,decimal user,decimal year,string branch,bool closing)
    {
        var repo=_unitOfWork.FinalDemand;
        var demand=_unitOfWork.EcsDemand;
        var summary=await repo.SummaryAsync(branch,day,year,user,closing);
        List<Mem_Demand> issued=[];
        Dictionary<decimal,decimal> issuedOffices=[];
        if (closing)
        {
            var period=await repo.PeriodAsync(branch,day,true);
            var approval=await _unitOfWork.DailyLoanInterest.CutoverAsync(branch);
            using var evidence=JsonDocument.Parse(approval?.Evidence ?? "{}");
            if (!evidence.RootElement.TryGetProperty("future_dated_demand",out var authorised) ||
                authorised.ValueKind!=JsonValueKind.True)
                throw new InvalidOperationException("Confirm permission for future-dated demand entries in branch cutover evidence.");
            var due=period.Due;
            var dueYear=await repo.YearAsync(branch,due);
            summary.Due_Date=DateOnly.FromDateTime(due);
            summary.Next_Date=DateOnly.FromDateTime(period.Next);
            summary.Replaced_Id=period.Preliminary;
            if (day.Month==3)
            {
                if (dueYear==year) throw new InvalidOperationException("Missing April financial year.");
                summary.Annual_Yr_Id=year;
                var payload=await _unitOfWork.DepositInterest.SnapshotAsync(branch,day)
                    ?? throw new InvalidOperationException("Missing closing deposit schedule.");
                var schedule=JsonSerializer.Deserialize<DepositSchedule>(payload)!;
                if (schedule.Year!=year || schedule.Through!=due.AddDays(-due.Day) ||
                    schedule.Lines.Any(x=>x.OpeningUnpaid+x.PeriodEarnings+x.Adjustments-x.PeriodPaid!=x.Recorded ||
                        x.Payable+x.Unreleased!=x.Recorded) ||
                    schedule.MemberDeposits==null || schedule.MemberDeposits.Any(x=>x.OpeningUnpaid+x.Earnings+x.Adjustments-x.Paid!=x.ClosingUnpaid
                        || x.Due+x.Unreleased!=x.ClosingUnpaid))
                    throw new InvalidOperationException("Closing deposit schedule does not reconcile.");
                var loans=await repo.LoanYearAsync(branch,day);
                summary.Year_Reconciliation=JsonSerializer.Serialize(new {schedule.Through,loans,terms=schedule.Lines.Count,
                    members=schedule.MemberDeposits.Count,closingUnpaid=schedule.Lines.Sum(x=>x.Recorded)+schedule.MemberDeposits.Sum(x=>x.ClosingUnpaid) });
            }
            List<Mem_Demand> carried=[];
            if (period.Preliminary is decimal prior)
            {
                var old=await demand.GetMasterForUpdateAsync(prior,branch) ?? throw new InvalidOperationException("Preliminary demand changed.");
                var lines=await demand.GetLinesAsync(prior,branch,true);
                var offices=await demand.GetStatusRowsForUpdateAsync(prior,branch);
                if (old.IsDemandUpdated || old.Ecs41_Origin!="preliminary" || old.DemandDate!=due ||
                    lines.Any(l=>l.Ecs41_Version!=old.Ecs41_Version) || offices.Any(o=>o.Ecs41_Version!=old.Ecs41_Version))
                    throw new InvalidOperationException("Preliminary demand version changed.");
                carried=Sundry(lines);
                old.DemandMaster_Delete=true;
                old.Ecs41_Reason="Superseded by month-end close";
                old.Ecs41_Changed_By=user;
                old.Ecs41_Changed_At=summary.Completed_At;
                foreach(var l in lines) l.Is_Active=false;
                foreach(var office in offices) office.is_Active=false;
                await _unitOfWork.CompleteAsync();
            }
            var build=await CalculateAsync(due,day,user,year,branch,carried:carried);
            issued=build.Lines;
            issuedOffices=issued.Select(l=>l.Mem_Id).Distinct().ToDictionary(id=>id,id=>build.Members[id].OfficeId);
            if (issued.Count>0)
            {
                var master=await PersistAsync(build,due,day,user,year,branch,"final",period.Preliminary);
                summary.Final_Id=master.Demand_Id;
                summary.Outcome="final";
                summary.Member_Count=issued.Select(x=>x.Mem_Id).Distinct().Count();
                summary.Office_Count=issued.Select(x=>build.Members[x.Mem_Id].OfficeId).Distinct().Count();
                (summary.Gross,summary.Excluded,summary.Salary_Total)=Totals(issued);
                await PostAccountsAsync(master.Demand_Id,due,user,dueYear,branch,issued,build,true);
                await PostSundryAsync(master,issued,carried,due,dueYear);
                await LinkInterestAsync(master,build,summary);
                master.IsDemandUpdated=true;
                await _unitOfWork.CompleteAsync();
            }
        }
        summary.Completed_At=DateTime.SpecifyKind(DateTime.UtcNow,DateTimeKind.Unspecified);
        var message=closing ? $"Demand {summary.Outcome} for {summary.Due_Date:dd-MM-yyyy}, salary {summary.Salary_Total:N2}."
            : "Daily interest recorded.";
        summary.Response=JsonSerializer.Serialize(new {message,requested=issued.Select(x=>new {x.Id,x.Mem_Id,office=issuedOffices[x.Mem_Id],x.Demand_Type,
            x.Loan_Id,x.Deposit_Id,x.TD_Id,x.Debtor_Led_Id,x.Stop_Demand,x.Total_Demand,x.Loan_Prl_Arrear,x.Loan_Prl_Current,
            x.Loan_Int_Arrear,x.Loan_Int_Current,x.Loan_PI_Arrear,x.Loan_PI_Current,x.Deposit_Current,x.Deposit_Arrear,
            x.Deposit_PI_Current,x.Deposit_PI_Arrear,x.RD_Demand,x.RD_PI_Calc,x.RD_PI_Arrear,x.Debtor_Current,x.Debtor_Arrear}) });
        repo.Stage(new[]{summary});
        await _unitOfWork.CompleteAsync();
        return message;
    }

    public static Mem_Trn SundryEntry(Mem_Demand_Master master,Mem_Demand line,decimal dueYear)
    {
        if (master.Ecs41_Origin!="final" || master.DemandDate==null || master.BrCode!=line.BrCode ||
            master.Demand_Id!=line.Demand_Id || line.Demand_Type!="S" || !line.Is_Active ||
            line.Ecs41_Debtor_Total!=Money(line.Debtor_Total) || line.Debtor_Total<=0 || dueYear<=0)
            throw new InvalidOperationException("Invalid final debtor entry.");
        return DebtorRow(master,line,dueYear,line.Ecs41_Debtor_Total.Value);
    }

    private static Mem_Trn DebtorRow(Mem_Demand_Master master,Mem_Demand line,decimal dueYear,decimal amount) =>
        new Mem_Trn { BrCode=master.BrCode,Mem_Id=line.Mem_Id,Led_Id=line.Debtor_Led_Id,
            Trn_Type=1,Status="D",Trn_Date=master.DemandDate!.Value.Date,Usr_Id=master.Usr_Id,Yr_Id=dueYear,
            Voc_Id=BranchScopedId.Floor(master.BrCode!),Demand_Amt=amount,Voc_Status="V" };

    private async Task PostSundryAsync(Mem_Demand_Master master,List<Mem_Demand> issued,List<Mem_Demand> carried,
        DateTime due,decimal year)
    {
        if (carried.Count==0) return;
        var branch=master.BrCode!;
        var repo=_unitOfWork.FinalDemand;
        var keys=carried.ToDictionary(l=>(l.Mem_Id,l.Debtor_Led_Id));
        var lines=issued.Where(l=>l.Demand_Type=="S").ToList();
        if (lines.Count!=keys.Count) throw new InvalidOperationException("Incomplete sundry carry-forward.");
        var members=lines.Select(l=>l.Mem_Id).Distinct().ToArray();
        var ledgers=lines.Select(l=>l.Debtor_Led_Id).Distinct().ToArray();
        // Disabled branches use the original unversioned demand tables. The 41a
        // link trigger requires a versioned final and an enabled interest branch.
        bool legacy=master.Ecs41_Origin==null;
        var rows=lines.Select(l=>legacy ? DebtorRow(master,l,year,Money(l.Debtor_Total)) : SundryEntry(master,l,year)).ToList();
        await repo.AssignSundryAsync(branch,rows);
        var before=await repo.BalancesAsync(branch,members,ledgers);
        repo.Stage(rows);
        await _unitOfWork.CompleteAsync();
        var after=await repo.BalancesAsync(branch,members,ledgers);
        var links=new List<Ecs41SundryLink>();
        foreach(var (l,row) in lines.Zip(rows))
        {
            var key=(row.Mem_Id,row.Led_Id);
            var old=keys[key];
            if ((legacy ? Money(old.Debtor_Total) : old.Ecs41_Debtor_Total)!=row.Demand_Amt || before.GetValueOrDefault(key)!=after.GetValueOrDefault(key))
                throw new InvalidOperationException($"Debtor reconciliation failed for {key}.");
            if (legacy) continue;
            links.Add(new() {BrCode=branch,Due_Date=DateOnly.FromDateTime(due),Mem_Id=row.Mem_Id,Led_Id=row.Led_Id,
                Preliminary_Id=old.Demand_Id,Preliminary_Detail_Id=old.Id,Demand_Id=master.Demand_Id,Detail_Id=l.Id,
                Mem_Trn_Id=row.Mem_Trn_Id,Amount=row.Demand_Amt});
        }
        if (legacy) return;
        repo.Stage(links);
        await _unitOfWork.CompleteAsync();
    }

    private async Task LinkInterestAsync(Mem_Demand_Master master,Build build,EcsDayEndSummary summary)
    {
        var repo=_unitOfWork.FinalDemand;
        var lines=build.Lines.Where(l=>l.Demand_Type=="L").ToDictionary(l=>l.Loan_Id);
        var estimates=build.Projections.Where(p=>lines.ContainsKey(p.Detail_Id)).ToList();
        foreach(var p in estimates)
        {
            p.Demand_Id=master.Demand_Id;
            p.Detail_Id=lines[p.Detail_Id].Id;
        }
        summary.Projected=estimates.Sum(p=>p.Estimate);
        repo.Stage(estimates);
        var previous=await repo.DemandedAsync(master.BrCode!,build.Allocations.Select(a=>a.Event_Id).ToArray());
        foreach(var a in build.Allocations)
        {
            var line=lines[a.Destination_Id];
            a.Detail_Id=a.Destination_Id=line.Id;
            a.Demand_Id=master.Demand_Id;
        }
        repo.Stage(build.Allocations.Where(a=>!previous.Contains(a.Event_Id)));
        await _unitOfWork.CompleteAsync();
    }
}

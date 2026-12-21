using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using static Infin8.Coapp.BusinessLogic.EcsDailyLoanInterest;

namespace Infin8.Coapp.BusinessLogic;

public partial class EcsRecoveryHandler
{
    private EcsRecoveryInterestRepository Interest => _unitOfWork.RecoveryInterest;
    private sealed record ReceiptPlan(DateOnly Date,LoanInterestTerms Terms,DailyLoanBook Book,
        EcsDailyLoanInterestHandler.LoanPlan Plan,List<RecoveryPortion> Portions);

    private async Task LockAsync(EcsUserContextVM ctx)
    {
        await _unitOfWork.EcsRecovery.LockRecoveryWritesAsync(ctx.BrCode);
        await _unitOfWork.MemberDepositPayment.LockAsync(ctx.BrCode);
        if (await CheckBusinessDayAsync(ctx) is string error) throw new EcsRecoveryException(error);
    }

    private async Task CheckMappingsAsync(IEnumerable<Mem_Demand> lines,string branch)
    {
        var ledgers=(await _unitOfWork.EcsRecovery.GetLedgersAsync(branch)).ToLookup(x=>x.LedId);
        foreach(var line in lines.Where(l=>l.Total_Collection>0 && l.Demand_Type is "S" or "B"))
        {
            bool debtor=line.Demand_Type=="S";
            var id=debtor ? line.Debtor_Led_Id : line.Creditor_Led_Id;
            if (id==0 || id==Infin8.Coapp.Utility.BranchScopedId.Floor(branch) ||
                ledgers[id].Count()!=1 || ledgers[id].Single().SuspenseType!=(debtor?1:2))
                throw new EcsRecoveryException($"Check suspense mapping for ledger {id}, member {line.Mem_Id}.");
        }
    }

    private async Task ValidateOfficeAsync(Mem_Demand_Master master,decimal office,List<Mem_Demand> rows,
        IEnumerable<decimal> remitting,EcsUserContextVM ctx)
    {
        if (master.Ecs41_Origin!="final") return;
        if (await _unitOfWork.DepositInterest.CutoverAsync(ctx.BrCode,DateOnly.FromDateTime(ctx.CurrentDate))==null)
            throw new EcsRecoveryException("The branch is not enabled for final demand recovery.");
        var due=master.DemandDate!.Value.Date;
        if (due>ctx.CurrentDate.Date || await Interest.LaterCloseAsync(ctx.BrCode,DateOnly.FromDateTime(due)))
            throw new EcsRecoveryException("Check the recovery date and subsequent final periods.");
        var ids=remitting.Distinct().ToArray();
        var members=(await _unitOfWork.EcsRecovery.GetMembersByIdAsync(ids,ctx.BrCode)).ToDictionary(m=>m.MemId);
        var stops=(await _unitOfWork.EcsDemand.GetStoppedMemberIdsAsync(due,ctx.BrCode)).ToHashSet();
        foreach(var id in ids)
            if (!members.TryGetValue(id,out var member) || !member.IsOpen || member.IsInactive ||
                member.OfficeId!=office || stops.Contains(id) || rows.Any(l=>l.Mem_Id==id && l.Stop_Demand))
                throw new EcsRecoveryException($"Member {id} is stopped, inactive or outside this office.");
        if (rows.Any(l=>l.BrCode!=ctx.BrCode || l.Demand_Id!=master.Demand_Id ||
            l.Ecs41_Version!=master.Ecs41_Version || l.Is_Recovery_Saved))
            throw new EcsRecoveryException("The final office lines have changed or were already recovered.");

        // Compare to the immutable close response, not just the current member-office join.
        using var document=JsonDocument.Parse(await Interest.OriginalAsync(ctx.BrCode,master.Demand_Id));
        var expected=document.RootElement.GetProperty("requested").EnumerateArray()
            .Where(x=>x.GetProperty("office").GetDecimal()==office).ToDictionary(x=>x.GetProperty("Id").GetDecimal());
        if (expected.Count!=rows.Count(IsDemandLine)) throw new EcsRecoveryException("The final pay-office membership changed.");
        EcsDemandHandler.Totals(rows.Where(IsDemandLine));
        foreach(var l in rows.Where(IsDemandLine))
        {
            if (!expected.TryGetValue(l.Id,out var original) || original.GetProperty("Mem_Id").GetDecimal()!=l.Mem_Id ||
                original.GetProperty("Demand_Type").GetString()!=l.Demand_Type ||
                original.GetProperty("Stop_Demand").GetBoolean()!=l.Stop_Demand ||
                original.GetProperty("Total_Demand").GetDecimal()!=(decimal)l.Total_Demand ||
                original.GetProperty("Loan_Prl_Arrear").GetDouble()!=l.Loan_Prl_Arrear ||
                original.GetProperty("Loan_Prl_Current").GetDouble()!=l.Loan_Prl_Current ||
                original.GetProperty("Loan_Int_Arrear").GetDouble()!=l.Loan_Int_Arrear ||
                original.GetProperty("Loan_Int_Current").GetDouble()!=l.Loan_Int_Current ||
                original.GetProperty("Loan_PI_Arrear").GetDouble()!=l.Loan_PI_Arrear ||
                original.GetProperty("Loan_PI_Current").GetDouble()!=l.Loan_PI_Current ||
                original.GetProperty("Deposit_Current").GetDouble()!=l.Deposit_Current ||
                original.GetProperty("Deposit_Arrear").GetDouble()!=l.Deposit_Arrear ||
                original.GetProperty("Deposit_PI_Current").GetDouble()!=l.Deposit_PI_Current ||
                original.GetProperty("Deposit_PI_Arrear").GetDouble()!=l.Deposit_PI_Arrear ||
                original.GetProperty("RD_Demand").GetDouble()!=l.RD_Demand ||
                original.GetProperty("RD_PI_Calc").GetDouble()!=l.RD_PI_Calc ||
                original.GetProperty("RD_PI_Arrear").GetDouble()!=l.RD_PI_Arrear ||
                original.GetProperty("Debtor_Current").GetDouble()!=l.Debtor_Current ||
                original.GetProperty("Debtor_Arrear").GetDouble()!=l.Debtor_Arrear ||
                original.GetProperty("Loan_Id").GetDecimal()!=l.Loan_Id || original.GetProperty("TD_Id").GetDecimal()!=l.TD_Id ||
                original.GetProperty("Deposit_Id").GetInt32()!=l.Deposit_Id || original.GetProperty("Debtor_Led_Id").GetDecimal()!=l.Debtor_Led_Id)
                throw new EcsRecoveryException($"Check original demand line {l.Id} and office.");
        }
    }

    private async Task DailyInputsAsync(RevisionInputs inputs,List<Mem_Demand> lines,decimal demandId,EcsUserContextVM ctx)
    {
        var branch=ctx.BrCode;
        var day=DateOnly.FromDateTime(ctx.CurrentDate);
        var due=DateOnly.FromDateTime(inputs.DueDate);
        var cutover=await _unitOfWork.DepositInterest.CutoverAsync(branch,day)
            ?? throw new EcsRecoveryException("Final recovery requires active coverage.");
        inputs.Daily=true;
        var debtors=EcsDemandHandler.Sundry(lines);
        if (debtors.Count>0)
        {
            var links=(await Interest.LinksAsync(branch,demandId)).ToDictionary(x=>x.Detail_Id);
            var moves=(await Interest.DebtorsAsync(branch,debtors.Select(x=>x.Mem_Id).Distinct().ToArray(),
                debtors.Select(x=>x.Debtor_Led_Id).Distinct().ToArray())).ToLookup(x=>(x.Member,x.Ledger));
            foreach(var l in debtors)
            {
                if (!links.TryGetValue(l.Id,out var link) || link.Amount!=l.Ecs41_Debtor_Total || link.Due_Date!=due ||
                    link.Led_Id!=l.Debtor_Led_Id || link.Mem_Id!=l.Mem_Id)
                    throw new EcsRecoveryException($"Missing or changed sundry link {l.Id}.");
                var key=(l.Mem_Id,l.Debtor_Led_Id);
                inputs.DueTo[key]=(double)EcsRecoveryInterest.DebtorCap(link.Amount,inputs.DueDate,moves[key]);
            }
        }

        var loans=lines.Where(l=>l.Demand_Type=="L").ToDictionary(l=>l.Loan_Id);
        var ids=loans.Keys.Concat(inputs.OpenLoans.Select(l=>l.LoanId)).Distinct().ToArray();
        if (ids.Length==0) return;
        var book=await _unitOfWork.DailyLoanInterest.ReadAsync(branch,day,onlyLoans:ids);
        var accounts=book.Accounts.ToDictionary(a=>a.Loan.Loan_Id);
        var projections=(await Interest.ProjectionsAsync(branch,demandId)).ToLookup(p=>p.Request.Detail_Id);
        var absent=ids.Except(accounts.Keys).ToArray();
        var closed=await Interest.ClosedAsync(branch,absent);
        var history=await _unitOfWork.DailyLoanInterest.HistoryAsync(branch,absent,day);
        void Record(Mem_Demand line,RecoveryProjection p,decimal actual,DateOnly effective)
        {
            var request=p.Request;
            if (request.Due_Date!=due || line.Is_Appropriated && p.Actual!=actual)
                throw new EcsRecoveryException($"Projection changed on loan {line.Loan_Id}. Reject and appropriate again.");
            inputs.Results.Add(new() { BrCode=branch,Detail_Id=line.Id,Stream_Id=request.Stream_Id,
                Revision=p.Revision+1,Actual=actual,As_Of=day,Usr_Id=ctx.UsrId,
                Evidence=JsonSerializer.Serialize(new {request.Period_Start,request.Due_Date,request.Estimate,
                    actual,variance=actual-request.Estimate,receipt=effective,demandId,loan=line.Loan_Id}) });
        }
        foreach(var id in ids)
        {
            loans.TryGetValue(id,out var line);
            if (!accounts.TryGetValue(id,out var account))
            {
                if (!closed.Contains(id) || line==null || inputs.Loans.GetValueOrDefault(id)?.MemId!=line.Mem_Id)
                    throw new EcsRecoveryException($"Missing or unverified loan {id}.");
                foreach(var p in projections[line.Id])
                {
                    var stream=p.Request.Stream_Id;
                    if (!history.Coverage.Any(c=>c.Account_Id==id && c.Stream_Id==stream))
                        throw new EcsRecoveryException($"Missing closed loan history for {id}.");
                    Record(line,p,EcsRecoveryInterest.Actual(p.Request,history.Events[stream]),due);
                }
                // A closed loan cannot be paid or receive an advance.
                inputs.Loans.Remove(id);
                inputs.AppropriationLoans.Remove(id);
                continue;
            }
            if (line!=null && account.Loan.Mem_Id!=line.Mem_Id)
                throw new EcsRecoveryException($"Member changed for loan {id}.");
            var rows=book.Rows[id].ToList();
            var effective=EcsRecoveryInterest.Effective(due,account.Loan.San_Date,rows,day);
            var streams=book.Coverage[id].ToDictionary(c=>c.Head);
            if (!streams.TryGetValue(Ordinary,out var ordinary) && !account.OrdinaryExempt)
            {
                if (line==null && effective==day) continue; // Today's new advance, no closed days.
                throw new EcsRecoveryException($"Missing daily interest opening for loan {id}.");
            }
            var terms=EcsDailyLoanInterestHandler.Terms(account,ordinary);
            if (streams.Values.Any(c=>c.Reconciled_By==null || c.Direction!="receivable") ||
                (account.CollectionRule!=null || EcsInterestCalculator.PenalApplies(terms.PenalApplication)) && !streams.ContainsKey(Penal))
                throw new EcsRecoveryException($"Reconcile interest streams on loan {id}.");
            var plan=EcsDailyLoanInterestHandler.Plan(account,book,streams,day,effective,
                new DtoDayProcess {BrCode=branch,ProcessDate=ctx.CurrentDate,Created_By=ctx.UsrId,YrId=ctx.YrId},cutover);
            var portions=streams.Values.SelectMany(c=>EcsRecoveryInterest.Eligible(book.Events[c.Stream_Id],
                book.Allocations[c.Stream_Id],plan,c.Stream_Id,day,effective)).ToList();
            inputs.Receipts[id]=new(effective,terms,book,plan,portions);
            if (line==null) continue;
            inputs.Fresh[id]=new(effective.ToDateTime(TimeOnly.MinValue),0,effective.ToDateTime(TimeOnly.MinValue),0,
                EcsInterestCalculator.PenalApplies(terms.PenalApplication) ? effective.ToDateTime(TimeOnly.MinValue) : null);
            foreach(var p in projections[line.Id])
            {
                var request=p.Request;
                if (request.Due_Date!=due || !streams.Values.Any(c=>c.Stream_Id==request.Stream_Id))
                    throw new EcsRecoveryException($"Projection does not match loan {id}.");
                var actual=EcsRecoveryInterest.Actual(request,book.Events[request.Stream_Id].Concat(plan.Events));
                Record(line,p,actual,effective);
            }
        }
    }

    private async Task<List<EcsPriorityHead>> PrioritiesAsync(string branch) =>
        (await _unitOfWork.EcsRecovery.GetPrioritiesAsync(branch)).Where(p=>!string.IsNullOrWhiteSpace(p.PriorityType))
            .Select(p=>new EcsPriorityHead(p.PriorityNo??0,p.PriorityType!.Trim().ToUpperInvariant(),
                p.Scheme_Id??0,p.Deposit_Id??0,p.PriorityLed_Id??0)).ToList();

    private static IEnumerable<double> Split(Mem_Demand l) =>
        [l.Loan_Prl_Arrear_Collection,l.Loan_Prl_Current_Collection,l.Loan_Int_Arrear_Collection,l.Loan_Int_Current_Collection,
         l.loan_PI_Arrear_Collection,l.Loan_PI_Current_Collection,l.Deposit_Arrear_Collection,l.Deposit_Current_Collection,
         l.Deposit_Arrear_PI_Collection,l.Deposit_Current_PI_Collection,l.Debtor_Arrear_Collection,l.Debtor_Current_Collection,
         l.Debtor_Total_Collection,l.RD_Receipt,l.RD_PI_Receipt,l.Creditor_Collection,l.Total_Collection];

    private async Task RecheckSplitAsync(List<Mem_Demand> rows,RevisionInputs inputs,string branch,decimal zero)
    {
        var priorities=await PrioritiesAsync(branch);
        foreach(var group in rows.Where(l=>!l.Stop_Demand).GroupBy(l=>l.Mem_Id))
        {
            var amount=R(group.Sum(l=>l.Total_Collection));
            if (amount<=0) continue;
            var original=group.Where(IsDemandLine).ToList();
            var copy=JsonSerializer.Deserialize<List<Mem_Demand>>(JsonSerializer.Serialize(original))!;
            var requested=original.Where(l=>l.Demand_Type=="L").Select(l=>l.Loan_Id).ToHashSet();
            var other=inputs.OpenLoans.Where(l=>l.MemId==group.Key && !requested.Contains(l.LoanId)).Select(ToAppropriationLoan).ToList();
            var result=EcsDemandAppropriator.Appropriate(amount,copy,inputs.AppropriationLoans,other,priorities,zero,
                type=>new Mem_Demand { Demand_Type=type, Loan_Id=zero, Creditor_Led_Id=zero });
            static string Key(Mem_Demand l)=>$"{l.Demand_Type}/{l.Loan_Id}/{l.Creditor_Led_Id}/{string.Join(",",Split(l).Select(v=>v.ToString("R",System.Globalization.CultureInfo.InvariantCulture)))}";
            if (result.Unappropriated!=0 || !original.SelectMany(Split).SequenceEqual(copy.SelectMany(Split)) ||
                !group.Where(l=>l.Demand_Type is "A" or "B").Select(Key).Order().SequenceEqual(result.NewLines.Select(Key).Order()))
                throw new EcsRecoveryException($"Allocation changed for member {group.Key}. Reject and appropriate again.");
        }
    }

    private async Task CheckDepositDatesAsync(EcsRecoverySavePosting posting,DateOnly due,EcsUserContextVM ctx)
    {
        var day=DateOnly.FromDateTime(ctx.CurrentDate);
        if (day<=due) return;
        var deposits=posting.DepositTrns.Where(t=>t.Receipt_Amount>0).ToDictionary(t=>(t.Mem_Id,t.Deposit_Id));
        var rd=posting.RdTrns.Where(t=>t.DepositReceiptAmount>0).ToDictionary(t=>t.TD_Id);
        if (deposits.Count==0 && rd.Count==0) return;
        var book=await _unitOfWork.DepositInterest.ReadAsync(ctx.BrCode,ctx.CurrentDate,rd.Keys.ToArray());
        var members=deposits.Keys.Select(k=>k.Mem_Id).Concat(book.Accounts.Select(m=>m.Mem_Id)).Distinct().ToArray();
        var streams=(await Interest.DepositStreamsAsync(ctx.BrCode,members))
            .Where(c=>c.First_Uncovered>due && (c.Product=="D" ? deposits.ContainsKey((c.Member_Id,(int)c.Account_Id)) :
                rd.ContainsKey(c.Account_Id))).ToList();
        var history=(await Interest.IntervalsAsync(ctx.BrCode,streams.Select(c=>c.Stream_Id).ToArray(),due,day))
            .ToLookup(e=>e.Stream_Id);
        foreach(var c in streams)
        {
            decimal change=0;
            foreach(var e in history[c.Stream_Id])
            {
                using var doc=JsonDocument.Parse(e.Inputs);
                var data=doc.RootElement;
                if (c.Product=="D")
                {
                    var rule=data.GetProperty("rule").Deserialize<MemberDepositRule>()!;
                    int first=Math.Max(e.Period_Start.DayNumber,due.DayNumber+(rule.Basis=="opening"?1:0));
                    var amount=(decimal)deposits[(c.Member_Id,(int)c.Account_Id)].Receipt_Amount;
                    change+=amount*data.GetProperty("pct").GetDecimal()*Math.Max(0,e.Period_End.DayNumber-first)/(100m*rule.Days);
                }
                else
                {
                    var m=book.Accounts.Single(x=>x.TD_Id==c.Account_Id);
                    decimal received=data.GetProperty("received").GetDecimal();
                    var months=Infin8.Coapp.Utility.EcsRdRefundCalculator.CompletedMonths(m.ValueDate,e.Period_End.ToDateTime(TimeOnly.MinValue));
                    int Count(decimal balance)=>Math.Min(Math.Min(months,m.PeriodInMonths),
                        Infin8.Coapp.Utility.EcsRdReceiptAppropriator.InstalmentCount((double)balance,m.DepositAmount));
                    int n=Count(received+(decimal)rd[m.TD_Id].DepositReceiptAmount);
                    if (n!=Count(received) || e.Period_End>=DateOnly.FromDateTime(m.MaturityDate))
                        throw new EcsRecoveryException($"RD {m.TD_Id} needs an authorised maturity or instalment adjustment from {due}.");
                }
            }
            if (change!=0) throw new EcsRecoveryException($"Deposit {c.Member_Id}/{c.Account_Id} needs an authorised interest correction of {change} from {due}.");
        }
    }

    private async Task PostDailyAsync(EcsRecoverySavePosting posting,RevisionInputs inputs,EcsRecoveryIdAllocator allocator,
        EcsUserContextVM ctx)
    {
        var due=DateOnly.FromDateTime(inputs.DueDate);
        await CheckDepositDatesAsync(posting,due,ctx);
        var years=new Dictionary<DateTime,decimal>();
        foreach(var date in posting.LoanTrns.Select(t=>t.Trn_Date).Append(inputs.DueDate).Distinct())
            years[date]=await _unitOfWork.FinalDemand.YearAsync(ctx.BrCode,date);
        if (years.Values.Any(year=>year!=ctx.YrId))
            throw new EcsRecoveryException("A receipt outside the settlement year requires authorised year reconciliation.");
        foreach(var t in posting.MemTrns) t.Yr_Id=years[t.Trn_Date];
        foreach(var t in posting.DepositTrns) t.Yr_Id=years[t.Trn_Date];
        foreach(var t in posting.RdTrns) t.Yr_Id=years[t.Trn_Date];

        List<EcsInterestEvent> events=[];
        List<(EcsInterestEvent Event,EcsInterestAllocation Allocation)> pending=[];
        var receipts=posting.LoanTrns.ToList();
        foreach(var row in receipts)
        {
            row.Yr_Id=years[row.Trn_Date];
            var id=row.Loan_Id;
            if (!inputs.Receipts.TryGetValue(id,out var data))
            {
                if (row.Trn_Date.Date!=ctx.CurrentDate.Date || row.IntColl_Amt!=0 || row.PIColl_Amt!=0)
                    throw new EcsRecoveryException($"Missing receipt coverage for loan {id}.");
                continue;
            }
            if (data.Date!=DateOnly.FromDateTime(row.Trn_Date)) throw new EcsRecoveryException("Loan receipt date changed.");
            var end=data.Book.Coverage[id].Select(c=>c.First_Uncovered).DefaultIfEmpty(data.Date).Max();
            EcsRecoveryInterest.CheckBackdate(data.Terms,data.Book.Rows[id].ToList(),data.Book.Rates[id].ToList(),row,end,data.Portions);
            // Fill a holiday gap only once. A separate accrual row per interval lets
            // the database verify each head without duplicating receipt cash.
            foreach(var e in data.Plan.Events)
            {
                if (e.Source=="day_end")
                {
                    if (e.Amount>0) posting.LoanTrns.Add(EcsDailyLoanInterestHandler.CreateLedgerRow(e,id,
                        allocator.NextLoanTrnId(),allocator.NextLoanTrnSlNo(id)));
                    e.Source="recovery";
                }
                events.Add(e);
            }
            pending.AddRange(data.Plan.Settlements);
        }
        await _unitOfWork.EcsRecovery.AddSaveAsync(posting);
        await _unitOfWork.CompleteAsync();
        foreach(var group in events.GroupBy(e=>e.Stream_Id).SelectMany(g=>g.Select((e,i)=>(e,i))).GroupBy(x=>x.i).OrderBy(g=>g.Key))
        {
            Interest.Stage(group.Select(x=>x.e));
            await _unitOfWork.CompleteAsync();
        }
        await Interest.VerifyAsync(ctx.BrCode,events);
        foreach(var (e,allocation) in pending) allocation.Event_Id=e.Event_Id;
        Interest.Stage(pending.Select(p=>p.Allocation));
        foreach(var row in receipts)
            if (inputs.Receipts.TryGetValue(row.Loan_Id,out var data))
                Interest.Stage(EcsRecoveryInterest.Allocate(row,data.Portions));
    }
}

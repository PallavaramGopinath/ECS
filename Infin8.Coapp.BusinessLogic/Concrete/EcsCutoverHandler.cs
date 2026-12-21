using System.Diagnostics;
using System.Text.Json;
using Infin8.Coapp.Dto;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using static Infin8.Coapp.BusinessLogic.EcsDailyLoanInterest;
using static Infin8.Coapp.BusinessLogic.EcsDailyDepositInterest;

namespace Infin8.Coapp.BusinessLogic;

public sealed record ShadowAmount(CutoverHead Key,decimal Additional,decimal Closing,decimal? Due);
public sealed record ShadowDemand(DateTime Due,int Lines,decimal Gross,decimal Excluded,decimal Salary,decimal Projected);

public partial class EcsDemandHandler
{
    // Rehearse final sundry selection with the preview planner. No daily rows have been persisted.
    internal async Task<ShadowDemand> ShadowAsync(DtoDayProcess p,DemandPeriod period,EcsProductRules rules)
    {
        var branch=p.BrCode!;
        var carried=period.Preliminary is decimal id ?
            Sundry(await _unitOfWork.EcsDemand.GetLinesAsync(id,branch,false)) : new List<Mem_Demand>();
        var build=await CalculateAsync(period.Due,p.ProcessDate,p.Created_By,p.YrId,branch,
            carried:carried,shadowOpening:DateOnly.FromDateTime(p.ProcessDate),shadowRules:rules);
        if(build.Warnings.Count>0) throw new InvalidOperationException(string.Join(" ",build.Warnings));
        if(build.Lines.Any(l=>build.Members[l.Mem_Id].OfficeId<=0))
            throw new InvalidOperationException("Unmapped pay office in shadow demand.");
        var totals=Totals(build.Lines);
        return new(period.Due,build.Lines.Count,totals.Gross,totals.Excluded,totals.Salary,build.SalaryEstimates.Values.Sum());
    }
}

public sealed record CutoverReport(string Branch,DateOnly Candidate,bool Open,int PrecisionRows,
    List<OpeningReview> Openings,List<ShadowAmount> Planned,List<string> Blockers,List<ShadowWindow> Windows,long Milliseconds,ShadowDemand? Demand,List<OpeningControl> PenaltyBalances)
{
    public List<HeadAssessment> Inventory { get; init; }=[];
    public EcsAccountingReview? Accounting { get; init; }
    public List<OpeningDraft> Preparation { get; init; }=[];
    public EcsLegacyReconciliation? Reconciliation { get; init; }
    public NextPeriodReview? Target { get; init; }
    public int RequiredStreams=>Inventory.Count(x=>x.RequiresStream);
    public int ApprovedExclusions=>Inventory.Count(x=>(x.Treatment is "non-interest" or "historically-settled") && x.Reasons.Count==0);
    public int CollectionOnly=>Inventory.Count(x=>x.Treatment=="collection-only");
    public int Unresolved=>Inventory.Count(x=>x.Reasons.Count>0);
    public bool Ready=>Accounting is { Issues.Count:0 } && Preparation.Count==RequiredStreams && Preparation.All(d=>d.Prepared) && Reconciliation is { Issues.Count:0 } && Target!=null && Unresolved==0 &&
        ReadinessInventory.SameKeys(Inventory.Where(x=>x.RequiresStream).Select(x=>x.Key),Openings.Select(x=>x.Key)) &&
        ReadinessInventory.SameKeys(Openings.Select(x=>x.Key),Planned.Select(x=>x.Key)) && Open && Blockers.Count==0 && Openings.All(x=>x.Matched)
        && Planned.Count==Openings.Count && Windows.Count==4 &&
        Windows.Select(w=>w.Name).ToHashSet().SetEquals(["ordinary","month","March","April"]) && Windows.All(x=>x.Matched);
}

public sealed partial class EcsCutoverHandler(IUnitOfWork work)
{
    private static DateOnly Date(DateTime t)=>DateOnly.FromDateTime(t);
    private static DateOnly? Stamp(DateTime? t)=>t.HasValue ? Date(t.Value) : null;
    private static bool Invalid(Exception ex)=>ex is InvalidOperationException or EcsRecoveryException
        or ArgumentException or JsonException or FormatException or KeyNotFoundException or OverflowException;

    public async Task<CutoverReport> InspectAsync(string branch)
    {
        var watch=Stopwatch.StartNew();
        var repo=work.FinalDemand;
        var inv=await repo.InventoryAsync(branch);
        if(!await new EcsDepositInterestHandler(work).IsEcs(branch))
            throw new InvalidOperationException("Only ECS branches can be rehearsed.");
        List<string> errors=inv.Issues.Select(i=>$"{i.Issue} ({i.Reference})").ToList();
        List<OpeningReview> openings=[];
        List<ShadowAmount> planned=[];
        var active=inv.Calendar.Where(d=>d.Calendar_Status=="B").ToList();
        var last=inv.Calendar.LastOrDefault(d=>d.Calendar_Status=="E");
        var candidate=active.FirstOrDefault() ?? inv.Calendar.FirstOrDefault(d=>d.Calendar_Status=="N" &&
            (last==null || d.Calendar_Date>last.Calendar_Date)) ?? throw new InvalidOperationException("No candidate business date.");
        var date=candidate.Calendar_Date;
        var day=Date(date);
        var next=new DateTime(date.Year,date.Month,1).AddMonths(1);
        if(active.Count!=1) errors.Add($"Expected one open day, found {active.Count}. Candidate is diagnostic only.");
        if(last!=null && last.Calendar_Date>=date) errors.Add("Closed day on or after proposed opening.");
        var calendar=inv.Calendar.Where(d=>d.Calendar_Date>=date && d.Calendar_Date<next.AddMonths(1)).ToList();
        if(calendar.Count!=(next.AddMonths(1)-date).Days || calendar.Where((d,i)=>d.Calendar_Date!=date.AddDays(i)
            || i>0 && d.Calendar_Status is not ("H" or "N")).Any())
            errors.Add("Incomplete or conflicting calendar through next month.");
        var closing=calendar.Where(d=>d.Calendar_Date>date && d.Calendar_Date<next).All(d=>d.Calendar_Status=="H");
        var end=ExclusiveEnd(day,closing);
        var process=new DtoDayProcess { BrCode=branch,ProcessDate=date,YrId=candidate.Yr_Id,Created_By=inv.Registration?.Reviewed_By??0 };
        try
        {
            await repo.CheckYearAsync(branch,date,candidate.Yr_Id);
            if(active.Count==1 && process.Created_By>0)
                CalendarHandler.ValidateCalendar(process,await repo.CalendarAsync(branch,date));
        }
        catch(InvalidOperationException e) { errors.Add(e.Message); }
        var inventory=new ReadinessInventory();
        var target=await repo.NextPeriodAsync(branch,next);
        var collisions=ReadinessInventory.Collisions(target);
        errors.AddRange(collisions);
        DemandPeriod? period=null;
        try
        {
            period=await repo.PeriodAsync(branch,date,true);
            var dueYear=await repo.YearAsync(branch,period.Due);
            await repo.CheckYearAsync(branch,period.Due,dueYear);
            if(date.Month==3 && dueYear==candidate.Yr_Id) errors.Add("April year is not distinct.");
        }
        catch(InvalidOperationException e)
        {
            if(collisions.Count==0 || !e.Message.StartsWith("Conflicting or unposted demand",StringComparison.Ordinal))
                errors.Add(e.Message);
        }
        errors.AddRange(CalendarHandler.Blockers(await repo.StagingAsync(branch,date)));
        if(inv.Completed+inv.Allocations>0 || inv.Events.Any(e=>e.Kind!="opening"))
            errors.Add("Existing daily processing or allocations require investigation.");
        if(inv.ZeroVouchers>0) errors.Add("A voucher uses the reserved branch zero ID.");
        var rules=EcsProductRules.Empty;
        try { rules=EcsProductRules.Read(branch,inv.Registration?.Evidence); }
        catch(Exception e) when(Invalid(e)) { errors.Add(e.Message); }
        foreach(var activity in inv.OtherLedgers)
        {
            var key=new CutoverHead("MEM",0,activity.Ledger,$"type-{activity.Type}");
            bool approved=false;
            try
            {
                var rule=rules.Resolve(branch,"MEM",activity.Ledger,0,activity.Ledger,"ordinary",day,end.AddDays(-1));
                approved=rule?.Treatment=="separate-product" && activity.Type==3 && rule.SourceRule=="dividend";
            }
            catch(Exception e) when(Invalid(e)) { errors.Add(e.Message); }
            inventory.Add(key,activity.Ledger,activity.Calculated-activity.Paid,"separate-product",false,
                approved ? [] : ["ledger-classification-required"]);
            if(!approved) errors.Add($"Review member ledger {activity.Ledger} transaction type {activity.Type}.");
        }
        foreach(var saved in inv.Schedules)
        {
            try
            {
                var schedule=JsonSerializer.Deserialize<DepositSchedule>(saved.Payload);
                if(schedule==null || !schedule.Saved || schedule.Year!=saved.Yr_Id || schedule.BusinessDate!=saved.BusinessDate ||
                    schedule.Through!=new DateTime(saved.BusinessDate.Year,3,31) || schedule.Lines.GroupBy(x=>x.Id).Any(g=>g.Count()>1)
                    || schedule.Balances().Any(x=>!x.Balanced))
                {
                    errors.Add($"Check archived schedule {saved.Yr_Id}.");
                    continue;
                }
                var archive=(await repo.OpeningControlsAsync(branch,saved.BusinessDate.AddDays(1)))
                    .ToDictionary(t=>(t.Product,t.Account,t.Member));
                foreach(var x in schedule.Lines)
                    if(archive.GetValueOrDefault(("TERM",x.Id,0m))?.Ordinary!=x.Recorded)
                        errors.Add($"Term {x.Id} differs from annual ledger for {saved.Yr_Id}.");
                foreach(var x in schedule.MemberDeposits??[])
                    if(archive.GetValueOrDefault(("D",x.Scheme,x.Member))?.Ordinary!=x.ClosingUnpaid)
                        errors.Add($"Deposit {x.Member}/{x.Scheme} differs from annual ledger for {saved.Yr_Id}.");
            }
            catch(Exception e) when(Invalid(e)) { errors.Add($"Unreadable schedule {saved.Yr_Id}."); }
        }

        var grouped=inv.Streams.GroupBy(CutoverHead.Of).ToList();
        foreach(var duplicate in grouped.Where(g=>g.Count()>1)) errors.Add($"Duplicate checkpoint {duplicate.Key}.");
        var streams=grouped.Where(g=>g.Count()==1).ToDictionary(g=>g.Key,g=>g.Single());
        var events=inv.Events.ToLookup(e=>e.Stream_Id);
        var seen=new HashSet<CutoverHead>();
        List<OpeningDraft> preparation=[];
        Dictionary<CutoverHead,OpeningApproval> approvals=[];
        try { approvals=EcsOpeningPreparation.Reviews(inv.Registration?.Evidence).ToDictionary(x=>x.Key); }
        catch(Exception e) when(Invalid(e)) { errors.Add(e.Message); }
        EcsInterestCoverage? Match(CutoverHead key,IEnumerable<LegacyMovement> rows,ProductRule? collection=null)
        {
            if(!seen.Add(key)) throw new InvalidOperationException($"Duplicate inventory {key}.");
            var c=streams.GetValueOrDefault(key);
            var history=rows.ToList();
            var review=EcsCutoverReadiness.Reconcile(branch,key,day,history,c,c==null ? [] : events[c.Stream_Id]);
            approvals.Remove(key,out var approval);
            var draft=EcsOpeningPreparation.Prepare(branch,day,candidate.Yr_Id,key,history,collection,approval);
            preparation.Add(draft);
            if(c!=null && !EcsOpeningPreparation.Same(draft,c,events[c.Stream_Id]))
                review.Issues.Add("Persisted opening does not match the independent review.");
            openings.Add(review);
            return review.Matched ? c : null;
        }

        var terms=await work.DepositInterest.ReadAsync(branch,date);
        DailyLoanBook book;
        try { book=await work.DailyLoanInterest.ReadAsync(branch,day,end.AddDays(-1),rehearsal:rules); }
        catch(InvalidOperationException e) when(rules.HasRules)
        {
            errors.Add(e.Message);
            book=await work.DailyLoanInterest.ReadAsync(branch,day,end.AddDays(-1));
        }
        var future=(await repo.FutureRateLoansAsync(branch,date)).ToHashSet();
        var unassignedPenalties=new Dictionary<decimal,(CutoverHead Key,decimal Scheme)>();
        foreach(var a in book.Accounts)
        {
            var loan=a.Loan;
            var rows=book.Rows[loan.Loan_Id].ToList();
            if(!rows.Any(t=>t.Disb_Amt>0) && rows.All(t=>t.IntCalc_Amt==0 && t.PICalc_Amt==0 &&
                t.IntColl_Amt==0 && t.PIColl_Amt==0 && t.PrlColl_Amt==0)) continue;
            var key=new CutoverHead("LOAN",loan.Mem_Id,loan.Loan_Id,Ordinary);
            var prior=rows.Where(t=>t.Trn_Date<date).ToList();
            var openingAmount=prior.Sum(t=>(decimal)t.IntCalc_Amt-(decimal)t.IntColl_Amt);
            var piBalance=prior.Sum(t=>(decimal)t.PICalc_Amt-(decimal)t.PIColl_Amt);
            var piKey=key with { Head=Penal };
            var principalOk=a.Scheme!=null && terms.Ledgers.Contains(a.Scheme.PrlLed_Id);
            if(!principalOk) errors.Add($"{key} Missing principal mapping.");
            bool possible=!a.OrdinaryExempt && !a.OrdinaryAccruingReviewed && loan.Roi==0 && !future.Contains(loan.Loan_Id) &&
                !book.Rates[loan.Loan_Id].Any(t=>t.Roi!=0) && !rows.Any(t=>t.IntCalc_Amt!=0 || t.IntColl_Amt!=0);
            List<string> reasons=[];
            if(!principalOk) reasons.Add("principal-mapping");
            if(possible)
            {
                reasons.Add("zero-rate-review");
                errors.Add($"{key} Verify non-interest classification or supply accrual rule.");
            }
            if(!a.OrdinaryExempt && (a.Scheme==null || !terms.Ledgers.Contains(a.Scheme.IntLed_Id)))
            {
                reasons.Add("interest-mapping");
                if(!possible) errors.Add($"{key} Missing interest mapping.");
            }
            inventory.Add(key,loan.Scheme_Id,openingAmount,a.OrdinaryExempt?"non-interest":possible?"unresolved":"accruing",
                !a.OrdinaryExempt,reasons.ToArray());
            var ordinary=a.OrdinaryExempt ? null : Match(key,rows.Select(t=>new LegacyMovement(t.Trn_Id,Date(t.Trn_Date),
                (decimal)t.IntCalc_Amt,(decimal)t.IntColl_Amt,Stamp(t.IntCalc_Date))));
            bool penal=!a.PenalExempt && EcsInterestCalculator.PenalApplies(a.Scheme?.PI_Application??0);
            if(!a.NoInterest)
            {
                try { penal=EcsInterestCalculator.PenalApplies(EcsDailyLoanInterestHandler.Terms(a,ordinary).PenalApplication); }
                catch(Exception e) when(Invalid(e)) { errors.Add($"{key} {e.Message}"); }
            }
            if(!rows.Any(t=>t.Disb_Amt>0)) errors.Add($"{key} Missing disbursement.");
            var heads=new Dictionary<string,EcsInterestCoverage>();
            if(ordinary!=null) heads.Add(Ordinary,ordinary);
            penal|=a.CollectionRule!=null;
            if(penal)
            {
                var mapped=a.Scheme!=null && terms.Ledgers.Contains(a.Scheme.PILed_Id);
                inventory.Add(piKey,loan.Scheme_Id,piBalance,a.CollectionRule==null?"accruing":"collection-only",true,mapped ? [] : ["penal-mapping"]);
                if(!mapped) errors.Add($"{piKey} Missing penal mapping.");
                var pi=Match(piKey,EcsOpeningPreparation.PenaltyRows(rows),a.CollectionRule);
                if(pi!=null) heads.Add(Penal,pi);
            }
            else if(a.PenalExempt) inventory.Add(piKey,loan.Scheme_Id,piBalance,"non-interest",false);
            else if(piBalance!=0) unassignedPenalties[loan.Loan_Id]=(piKey,loan.Scheme_Id);
            if(a.NoInterest || possible || heads.Count!=(penal?1:0)+(a.OrdinaryExempt?0:1)) continue;
            try
            {
                var plan=EcsDailyLoanInterestHandler.Plan(a,book,heads,day,end,process,day);
                foreach(var c in heads.Values)
                {
                    var add=plan.Events.Where(x=>x.Stream_Id==c.Stream_Id && x.Source=="day_end").Sum(x=>x.Amount);
                    var balance=rows.Sum(t=>c.Head==Ordinary ? (decimal)t.IntCalc_Amt-(decimal)t.IntColl_Amt :
                        (decimal)t.PICalc_Amt-(decimal)t.PIColl_Amt)+add;
                    var periods=Periods(events[c.Stream_Id].Concat(plan.Events.Where(x=>x.Stream_Id==c.Stream_Id)),[],day);
                    var allocated=plan.Settlements.Where(s=>s.Event.Stream_Id==c.Stream_Id).Sum(s=>s.Allocation.Amount);
                    var split=Balance(periods,day);
                    if(split.Unpaid-allocated!=balance || split.Due<allocated) errors.Add($"{key} {c.Head} shadow ledger mismatch.");
                    planned.Add(new(CutoverHead.Of(c),add,balance,split.Due-allocated));
                }
            }
            catch(Exception e) when(Invalid(e)) { errors.Add($"{key} {e.Message}"); }
        }
        var bands=await work.EcsRdReceipt.GetPenalTemplatesAsync(terms.Accounts.Select(m=>(decimal)m.TDScheme_Id).Distinct(),branch);
        foreach(var m in terms.Accounts)
        {
            if(!terms.Schemes.TryGetValue(m.TDScheme_Id,out var scheme) || scheme.TDSchemeType is not ("R" or "F" or "C"))
            { errors.Add($"Review term scheme {m.TDScheme_Id} account {m.TD_Id}."); continue; }
            var key=new CutoverHead(Product(scheme.TDSchemeType),m.Mem_Id,m.TD_Id,Ordinary);
            var rows=terms.Rows[m.TD_Id];
            inventory.Add(key,m.TDScheme_Id,rows.Where(t=>t.Trn_Date<date).Sum(t=>
                (decimal)t.InterestCalculatedAmount-(decimal)t.InterestPaidAmount),"accruing",true);
            var c=Match(key,rows.Select(t=>new LegacyMovement(t.TDTrn_Id,Date(t.Trn_Date),(decimal)t.InterestCalculatedAmount,
                (decimal)t.InterestPaidAmount,Stamp(t.InterestAppliedDate))));
            if(!terms.Ledgers.Contains(scheme.Led_Id) || !terms.Ledgers.Contains(scheme.IntLed_Id))
                errors.Add($"{key} Missing deposit ledger mapping.");
            var rule=terms.Rules.GetValueOrDefault(m.TD_Id);
            if(rule?.Method=="review" || rule==null && key.Product!="RD" && m.CompoundFrequency==1)
                errors.Add($"{key} Contract method requires review.");
            if(c==null) continue;
            try
            {
                var total=rows.Sum(t=>(decimal)t.InterestCalculatedAmount);
                var paid=rows.Sum(t=>(decimal)t.InterestPaidAmount);
                if(total!=c.Posted_Target || paid>total || rows.Any(t=>t.DepositPaidAmount!=0) ||
                    key.Product!="RD" && rows.Sum(t=>(decimal)t.DepositReceiptAmount)!=(decimal)m.DepositAmount)
                    errors.Add($"{key} Reconcile principal, existing calculations and payments.");
                var add=Term(m,scheme.TDSchemeType,rule?.Method=="legacy",rows,c,end,bands).Sum(x=>x.Amount);
                var pos=Position(m,scheme.TDSchemeType,end.AddDays(-1),total+add,paid);
                if(pos.Due+pos.Unreleased!=total+add-paid || pos.Due<0) errors.Add($"{key} Contract split mismatch.");
                planned.Add(new(key,add,total+add-paid,pos.Due));
            }
            catch(Exception e) when(Invalid(e)) { errors.Add($"{key} {e.Message}"); }
        }
        var deposits=await work.DepositInterest.MembersAsync(branch,date);
        foreach(var group in deposits.Rows.GroupBy(t=>(t.Mem_Id,t.Deposit_Id)))
        {
            var (member,id)=group.Key;
            var principal=group.Sum(t=>(decimal)t.Receipt_Amount-(decimal)t.Paid_Amount);
            var booked=group.Sum(t=>(decimal)t.Interest_Calculated_Amount-(decimal)t.Interest_Paid_Amount);
            if(principal==0 && booked==0) continue;
            var scheme=deposits.Schemes.GetValueOrDefault(id);
            var key=new CutoverHead("D",member,id,Ordinary);
            List<string> reasons=[];
            if(scheme==null) reasons.Add("missing-scheme");
            if(principal<0) reasons.Add("negative-principal");
            if(scheme==null || !terms.Ledgers.Contains(scheme.Led_Id)) reasons.Add("principal-mapping");
            bool exempt=false;
            bool reviewedAccrual=false;
            try
            {
                reviewedAccrual=rules.Resolve(branch,"D",id,member,id,Ordinary,day,end.AddDays(-1))?.Treatment=="accruing";
                exempt=rules.MemberExempt(branch,member,id,day,end.AddDays(-1),group,deposits.Rates[id],streams.ContainsKey(key));
            }
            catch(Exception e) when(Invalid(e)) { reasons.Add(e.Message); }
            var rates=deposits.Rates[id];
            var possible=!exempt && !reviewedAccrual && !rates.Any(r=>r.Interest_Rate!=0) &&
                !group.Any(t=>t.Interest_Calculated_Amount!=0 || t.Interest_Paid_Amount!=0);
            if(possible) reasons.Add("zero-rate-review");
            if(!exempt && scheme!=null && !terms.Ledgers.Contains(scheme.Interest_Led_id))
                reasons.Add("interest-mapping");
            if(!exempt && !rates.Any(r=>r.Wef<=day)) reasons.Add("missing-effective-rate");
            if(scheme?.Is_Active==false) reasons.Add("inactive-scheme-balance");
            if(reasons.Count>0) errors.Add($"{key} {string.Join(", ",reasons)}.");
            inventory.Add(key,id,group.Where(t=>t.Trn_Date<date).Sum(t=>(decimal)t.Interest_Calculated_Amount-
                (decimal)t.Interest_Paid_Amount),exempt?"non-interest":possible?"unresolved":"accruing",!exempt,reasons.ToArray());
            if(exempt) continue;
            var c=Match(key,group.Select(t=>new LegacyMovement(t.Trn_Id,Date(t.Trn_Date),
                (decimal)t.Interest_Calculated_Amount,(decimal)t.Interest_Paid_Amount,Stamp(t.Interest_Calculated_Date))));
            if(scheme==null || c==null || reasons.Count>0) continue;
            try
            {
                var rule=MemberDepositRule.Read(c,scheme.Interest_Calculation_Period);
                var steps=Member(rule,c,group,deposits.Rates[id],end).ToList();
                var payments=group.Where(t=>Date(t.Trn_Date)>=c.Opening_Date).Sum(t=>(decimal)t.Interest_Paid_Amount);
                var pos=MemberPosition(c,events[c.Stream_Id],end.AddDays(-1),payments,steps,false);
                if(pos.Due+pos.Unreleased!=booked+pos.Fresh) errors.Add($"{key} Deposit split mismatch.");
                planned.Add(new(key,pos.Fresh,booked+pos.Fresh,pos.Due));
            }
            catch(Exception e) when(Invalid(e)) { errors.Add($"{key} {e.Message}"); }
        }
        var controls=await repo.OpeningControlsAsync(branch,date);
        var assessed=controls.Where(t=>t.Penal!=0).ToList();
        foreach(var credit in assessed.Where(t=>t.Penal<0))
            errors.Add($"Review {credit.Product} penalty credit {credit.Member}/{credit.Account}.");
        controls.AddRange((await work.DepositInterest.LoanBooksAsync(branch,day.AddDays(-1),null))
            .Select(t=>new OpeningControl("LOAN",t.Account,0,t.Ordinary,t.Penal)));
        var reconciliation=new EcsLegacyReconciliation(branch,day);
        var sources=await repo.LegacySourcesAsync(branch,day);
        var legs=await repo.LegacyLegsAsync(branch,sources.Select(x=>x.Voucher).Distinct().ToArray());
        reconciliation.Evaluate(inv.Registration?.Evidence,sources,legs,await repo.LegacyFieldsAsync(branch,day),
            await repo.DemandPinsAsync(branch),inv.PrecisionRows);
        if(reconciliation.Fields.Count>0)
        {
            var affected=reconciliation.Fields.Select(f=>f.Source).ToList();
            reconciliation.Trace(await repo.PrecisionTraceAsync(branch,day,
                affected.Where(f=>f.Product=="D").Select(f=>f.Member).Distinct().ToArray(),
                affected.Where(f=>f.Product=="LOAN").Select(f=>f.Account).Distinct().ToArray()));
        }
        errors.AddRange(reconciliation.Issues);
        var accepted=reconciliation.Allocations.Where(a=>a.State=="accepted")
            .ToDictionary(a=>(Product:a.Source.Product=="LOAN"?"LOAN":"TERM",a.Source.Account));
        var independent=controls.ToDictionary(t=>(t.Product,t.Account,t.Member));
        foreach(var item in openings)
        {
            var k=item.Key;
            var product=k.Product is "RD" or "FD" or "CC" ? "TERM" : k.Product;
            var control=independent.GetValueOrDefault((product,k.Account,product=="D"?k.Member:0));
            var ledger=k.Head==Penal ? control?.Penal : control?.Ordinary;
            if(item.Ledger!=(ledger??0)) item.Issues.Add($"Independent ledger differs ({ledger}).");
        }
        var scope=openings.Select(x=>(Product:x.Key.Product is "RD" or "FD" or "CC" ? "TERM" : x.Key.Product,
            x.Key.Account,Member:x.Key.Product=="D"?x.Key.Member:0,x.Key.Head)).ToHashSet();
        foreach(var t in controls)
        {
            if(t.Ordinary!=0 && !scope.Contains((t.Product,t.Account,t.Member,Ordinary)))
            {
                if(accepted.TryGetValue((t.Product,t.Account),out var closure) && closure.Raw==t.Ordinary &&
                    closure.Opening==0 && t.Penal==0)
                {
                    var s=closure.Source;
                    inventory.Add(new(s.Product,s.Member,s.Account,Ordinary),s.Scheme,closure.Opening,"historically-settled",false);
                    accepted.Remove((t.Product,t.Account));
                }
                else
                {
                    inventory.Add(new(t.Product,t.Member,t.Account,Ordinary),0,t.Ordinary,"unresolved",false,"outside-inventory");
                    errors.Add($"Outside inventory {t.Product}/{t.Member}/{t.Account} ordinary {t.Ordinary}.");
                }
            }
            if(t.Product=="LOAN" && t.Penal!=0 && !scope.Contains(("LOAN",t.Account,0m,Penal)))
            {
                var known=unassignedPenalties.Remove(t.Account,out var info);
                var key=known ? info.Key : new CutoverHead("LOAN",0,t.Account,Penal);
                inventory.Add(key,known ? info.Scheme : 0,t.Penal,"unresolved",false,
                    known ? ["outside-inventory","penal-rule-review"] : ["outside-inventory"]);
                errors.Add($"{key} Outside inventory · review penal rule and balance {t.Penal}.");
            }
        }
        foreach(var k in accepted.Keys) errors.Add($"Independent control mismatch for approved closure {k}.");
        foreach(var t in unassignedPenalties.Values) errors.Add($"{t.Key} Missing independent penal balance.");
        foreach(var key in approvals.Keys) errors.Add($"Unexpected or stale opening review {key}.");
        var cases=inventory.Cases;
        var byKey=cases.ToDictionary(x=>x.Key);
        foreach(var opening in openings) byKey[opening.Key].Reasons.AddRange(opening.Issues);
        var accounting=new EcsAccountingReview(branch,day);
        List<AccountingResolution> decisions=[];
        try { decisions=EcsAccountingReview.Read(inv.Registration?.Evidence); }
        catch(Exception e) when(Invalid(e)) { accounting.Issues.Add(e.Message); }
        var movements=await repo.AccountingMovementsAsync(branch,day,
            decisions.Where(d=>d.Key.Product=="LOAN").Select(d=>d.Key.Account).ToArray(),
            decisions.Where(d=>d.Key.Product=="D").Select(d=>d.Key.Member).ToArray());
        var corrections=await repo.LegacyLegsAsync(branch,decisions.Select(d=>d.Voucher).Distinct().ToArray());
        var plannedKeys=planned.Select(x=>x.Key).ToHashSet();
        accounting.Evaluate(movements,decisions,corrections,cases.Where(x=>x.Treatment=="collection-only" &&
            x.Reasons.Count==0 && plannedKeys.Contains(x.Key)).Select(x=>x.Key));
        errors.AddRange(accounting.Issues);
        foreach(var extra in streams.Keys.Except(seen)) errors.Add($"Unmatched checkpoint {extra}.");
        errors.AddRange(EcsCutoverReadiness.Evidence(inv.Registration,day,seen.Count,inv.PrecisionRows));
        if(!ReadinessInventory.SameKeys(seen,streams.Keys)) errors.Add($"Inventory {seen.Count} heads, registered {inv.Streams.Count}.");
        if(openings.Any(x=>!x.Matched)) errors.Add($"Unreconciled heads {openings.Count(x=>!x.Matched)}.");
        ShadowDemand? demand=null;
        if(closing)
        {
            if(period==null || errors.Count!=0 || !ReadinessInventory.SameKeys(seen,planned.Select(x=>x.Key)) || openings.Any(x=>!x.Matched))
                errors.Add("Month-end rehearsal requires reviewed openings and a valid demand period.");
            else
            {
                try { demand=await new EcsDemandHandler(work).ShadowAsync(process,period,rules); }
                catch(Exception e) when(Invalid(e)) { errors.Add($"Shadow demand failed. {e.Message}"); }
            }
        }
        var windows=await WindowsAsync(branch,inv,rules);
        foreach(var w in windows.Where(x=>!x.Matched)) errors.Add($"Unverified {w.Name} comparison.");
        return new(branch,day,active.Count==1,inv.PrecisionRows,openings,planned,errors.Distinct().ToList(),windows,watch.ElapsedMilliseconds,demand,assessed)
            { Inventory=cases,Target=target,Reconciliation=reconciliation,Preparation=preparation,Accounting=accounting };
    }
}

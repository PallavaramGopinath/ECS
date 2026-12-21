#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/41a-cutover-checks.cs
// Optional --ecs-test uses local PGUSER, PGPASSWORD and PGPORT in a read-only transaction.
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Infin8.Coapp.Utility;
using System.Text.Json;
using static Infin8.Coapp.BusinessLogic.EcsCutoverReadiness;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}

var day=new DateOnly(2026,4,1);
var key=new CutoverHead("LOAN",9,42,"ordinary");
var c=new EcsInterestCoverage { BrCode="1429",Account_Id=42,Member_Id=9,Product="LOAN",Stream_Id=7,
    Head="ordinary",Direction="receivable",Opening_Date=day,First_Uncovered=day,Anchor_Date=day,
    Opening_Unpaid=80,Opening_Due=30,Rule_Version="loan-41a-v1",Reconciled_By=2,Reconciled_At=new DateTime(2026,3,31) };
string Input(string meaning,string date)=>JsonSerializer.Serialize(new { sourceIds=new[]{11,12},
    boundary=new { date, meaning, exclusive="2026-04-01", reference="fixture" } });
c.Inputs=Input("inclusive","2026-03-31");
var rows=new List<LegacyMovement>{new(11,day.AddDays(-1),100,0,day.AddDays(-1)),new(12,day.AddDays(-1),0,20,null),
    new(13,day,900,0,day)};
EcsInterestEvent Part(int start,int end,decimal amount,int due)=>new() { BrCode="1429",Stream_Id=7,Head="ordinary",
    Kind="opening",Event_Id=-start,Source="legacy",Period_Start=day.AddDays(start),Period_End=day.AddDays(end),
    BusinessDate=day,Amount=amount,Due_Date=day.AddDays(due),Overdue_Date=day.AddDays(due+1) };
var parts=new[]{Part(-30,-10,30,-10),Part(-10,0,50,10)};
OpeningReview Review()=>Reconcile("1429",key,day,rows,c,parts);
Check(Review().Matched && Review().Ledger==80 && Review().Due==30,"prior paid once and no April leakage");
Check(!Reconcile("11005",key,day,rows,c,parts).Matched,"branch isolation");
Check(!Reconcile("1429",key,day,rows,null,[]).Matched,"no fabricated zero opening");
c.Inputs=Input("exclusive","2026-03-31");
Check(!Review().Matched,"one-day overlap blocked");
rows[0]=rows[0] with { Stamp=day };
c.Inputs=Input("exclusive","2026-04-01");
Check(Review().Matched,"exclusive cutoff retained");
c.Inputs=Input("contractual","2026-04-10");
Check(Review().Matched,"contractual release and coverage distinct");
c.Inputs=Input("unknown","2026-04-01");
Check(!Review().Matched,"ambiguous date rejected");
c.Inputs=Input("exclusive","2026-04-01");
parts[1].Period_Start=day.AddDays(-11);
Check(!Review().Matched,"overlap blocked");
parts[1].Period_Start=day.AddDays(-10);
parts[1].Due_Date=day;
Check(!Review().Matched,"due mismatch blocked");
parts[1].Due_Date=day.AddDays(10);
rows[1]=rows[1] with { Paid=110 };
Check(Review().Ledger==-10 && !Review().Matched,"credit preserved");
rows[1]=rows[1] with { Paid=20.00000000001m };
Check(Review().FractionalPaiseIds.SequenceEqual(new decimal[]{12}) && Review().Ledger==79.99999999999m,"preserve fractional paise and source ID");
Check(Evidence(new(){Cutover_Date=day,Expected_Heads=1,Evidence="{}"},day,2,1).Any(x=>x.Contains("precision")),
    "legacy precision requires evidence");
var calendar=Enumerable.Range(-2,4).Select(i=>new Business_Day { Calendar_Date=day.AddDays(i).ToDateTime(TimeOnly.MinValue),
    Yr_Id=i<0?1:2, Calendar_Status=i==-1?"H":"E" }).ToList();
var sample=EcsCutoverHandler.SelectWindows(calendar);
Check(sample.Single(w=>w.Name=="March").Exclusive==day && sample.Single(w=>w.Name=="April").Start==day,
    "March holiday handover");
calendar.RemoveAt(1);
Check(!EcsCutoverHandler.SelectWindows(calendar).Single(w=>w.Name=="March").Matched,"missing calendar cannot pass");
static void Reject(Action test,string label)
{
    try { test(); }
    catch(InvalidOperationException) { Check(true,label); return; }
    throw new InvalidOperationException(label);
}

var policy=new ProductRule("1429","LOAN",3,"ordinary","receivable","non-interest",
    day,day.AddYears(1),"contract","document",2);
EcsProductRules Rules(params ProductRule[] rules) => EcsProductRules.Read("1429",JsonSerializer.Serialize(new {product_rules=rules}));
var approved=Rules(policy);
Check(EcsProductRules.Exempt(approved.Resolve("1429","LOAN",3,9,42,"ordinary",day,day),false,false,false),
    "verified zero-rate head may omit interest only");
Check(!EcsProductRules.Exempt(null,false,false,false),"zero rates alone do not grant exemption");
Check(approved.Resolve("1429","LOAN",3,9,42,"penal",day,day)==null &&
    approved.Resolve("11005","LOAN",3,9,42,"ordinary",day,day)==null,"head and branch isolation");
Reject(()=>Rules(policy with {Reviewer=0}),"reviewer required");
Reject(()=>Rules(policy with {Account=42}),"account exception requires member and reason");
Reject(()=>Rules(policy with {Direction="payable"}),"direction must match product");
Reject(()=>approved.Resolve("1429","LOAN",3,9,42,"ordinary",day,day.AddYears(2)),"expiry inside coverage blocked");
Reject(()=>Rules(policy,policy).Resolve("1429","LOAN",3,9,42,"ordinary",day,day),"overlapping approvals blocked");
Reject(()=>EcsProductRules.Exempt(policy,true,false,false),"scheduled positive rate prevents exemption");
Reject(()=>EcsProductRules.Exempt(policy,false,true,false),"historical interest prevents silent exclusion");
Reject(()=>EcsProductRules.Exempt(policy,false,false,true),"existing interest stream requires review");
var dRule=Rules(policy with { Product="D",Direction="payable" });
Check(dRule.MemberExempt("1429",9,3,day,day,[new() { Receipt_Amount=50000,Penal_Interest_Received_Amount=5 }],[],false),
    "ordinary exemption preserves independent principal and penalties");
var invCases=new ReadinessInventory();
invCases.Add(key,3,210,"unresolved",false,"penal-rule-review");
invCases.Add(key,3,210,"unresolved",false,"outside-inventory");
Check(invCases.Cases.Count==1 && invCases.Cases.Single().Reasons.Count==2 && invCases.Cases.Sum(x=>x.Balance)==210,
    "merge reasons without duplicating amounts");
Check(!ReadinessInventory.SameKeys([key],[key with { Member=8 }]) &&
    !ReadinessInventory.SameKeys([key,key],[key,key]),"swapped identities and duplicate streams blocked");
var master=new Mem_Demand_Master { BrCode="1429",Demand_Id=55,IsDemandUpdated=true,Voc_Status="V",IsRecoveryUpdated=true };
Mem_Demand Detail(decimal id,string type)=>new() { Id=id,BrCode="1429",Mem_Id=9,Demand_Id=55,Is_Active=true,Demand_Type=type,Voc_Id=66 };
var normal=Detail(1,"L");
normal.Loan_Prl_Current=normal.Loan_Total=normal.Total_Demand=100;
normal.Restricted_Demand=75;
normal.Total_Demand2=90;
var stopped=Detail(2,"D");
stopped.Stop_Demand=true;
stopped.Deposit_Current=stopped.Deposit_Total=stopped.Total_Demand=20;
var nil=Detail(3,"L");
nil.Stop_Demand=true;
var a=Detail(4,"A");
a.Loan_Id=42;
a.Total_Collection=a.Loan_Total_Collection=a.Loan_Prl_Current_Collection=7;
var b=Detail(5,"B");
b.Creditor_Led_Id=22;
b.Total_Collection=b.Creditor_Collection=3;
List<Mem_Demand> history=[normal,stopped,nil,a,b];
HistoricalDemandControl Compare(decimal paid=10)=>EcsDemandHandler.CompareHistorical("1429",master,history,
    [new(66,new DateTime(2026,4,1),paid,paid)]);
var original=JsonSerializer.Serialize(history);
var control=Compare();
Check(control.Issues.Count==0 && control.Gross==120 && control.Excluded==20 && control.Salary==100 &&
    control.Advances==7 && control.Excess==3 && control.Collected==10 && control.Restricted==75 &&
    control.Revised==90 && control.StoppedZero==1,"historical demand separated from advance, excess, revised and restricted totals");
Check(original==JsonSerializer.Serialize(history),"historical comparison is immutable");
stopped.Deposit_Current=18;
stopped.Deposit_PI_Current=2;
stopped.Deposit_Total=22;
Check(Compare().LegacyDepositSubtotals.SequenceEqual(new decimal[]{2}) && Compare().Issues.Count==0,
    "legacy repeated deposit PI reported separately");
stopped.Deposit_Total=23;
Check(Compare().Issues.Count>0,"unknown subtotal difference blocked");
stopped.Deposit_Total=20;
a.Total_Collection=a.Loan_Total_Collection=a.Loan_Prl_Current_Collection=0;
Check(Compare(3).Issues.Count==0 && Compare(3).UncollectedAdvances.Count==1,"verified uncollected advance");
a.Voc_Id=77;
Check(Compare(3).Issues.Count>0,"unlinked zero advance rejected");
a.Voc_Id=66;
a.Total_Collection=a.Loan_Total_Collection=a.Loan_Prl_Current_Collection=7;
Check(Compare(9).Issues.Count>0,"voucher mismatch blocked");
Reject(()=>EcsDemandHandler.Totals(history),"production validation remains strict");
nil.Stop_Demand=false;
Check(Compare().Issues.Count>0,"zero active demand rejected");
nil.Stop_Demand=true;
nil.Loan_Int_Arrear=1;
Check(Compare().Issues.Count>0,"stopped zero with components rejected");
nil.Loan_Int_Arrear=0;
a.Total_Demand=a.Loan_Prl_Current=a.Loan_Total=2;
Check(Compare().Issues.Count>0,"recovery-only row containing demand rejected");
a.Total_Demand=a.Loan_Prl_Current=a.Loan_Total=0;
b.Demand_Type="X";
Check(Compare().Issues.Count>0,"unknown historical line rejected");
var preliminary=new DemandTrace(55,new DateTime(2026,5,1),"preliminary",0,0,[],[5],[],[],[]);
Check(ReadinessInventory.Collisions(new([preliminary],[])).Count==0 &&
    ReadinessInventory.Collisions(new([preliminary,preliminary],[])).Count>0 &&
    ReadinessInventory.Collisions(new([],[day])).Count>0,"preliminary, duplicate and verified zero differentiated");
// Phase 9a.2 synthetic evidence never enters the database.
var legacyDay=day.AddDays(-10);
var fd=new LegacySource("1429","FD",47,3,4,68,965,legacyDay,2,549,9518,0,0,9518,true,true,"contract-a");
var sibling=fd with { Account=112,RowId=966,Amount=3291,Paid=3291,Calculated=3291 };
var debit=new LegacyLeg("1429",549,2,legacyDay,1,68,12809,0,true);
var credit=debit with {LegId=2,Ledger=156,Debit=0,Credit=12809};
EcsLegacyReconciliation Audit(List<LegacySource> src,List<LegacyLeg> legs,List<LegacyDecision>? decisions=null,
    List<LegacyField>? fields=null,List<DemandPin>? pins=null,int expected=0)
{
    var x=new EcsLegacyReconciliation("1429",day);
    x.Evaluate(JsonSerializer.Serialize(new {reconciliation=decisions??[],legacy_precision_review="signed"}),
        src,legs,fields??[],pins??[],expected);
    return x;
}
LegacyDecision Sign(string id,string fingerprint,decimal amount) =>
    new("1429",day,id,EcsLegacyReconciliation.Version,fingerprint,amount,"accepted","voucher review","contract",
        1,DateTimeOffset.UnixEpoch.AddHours(1),2,DateTimeOffset.UnixEpoch.AddHours(2));
var proposal=Audit([fd,sibling],[debit,credit]).Allocations.First();
var signed=Sign(proposal.Key,proposal.Fingerprint,9518);
Check(proposal.Matched && proposal.GroupAmount==12809 && proposal.Opening==-9518 && proposal.State=="proposed",
    "matched group requires independent approval");
var bridged=Audit([fd,sibling],[debit,credit],[signed]);
Check(bridged.Issues.Count==0 && bridged.Totals.Single() is { Raw:-9518,Difference:9518,Opening:0 } &&
    bridged.Allocations.Last().Difference==0,"FD sibling remains balanced with no double allocation");
Check(!Audit([fd],[debit,credit],[signed]).Allocations.Single().Matched,"missing FD sibling blocked");
Check(Audit([fd,fd,sibling],[debit,credit],[signed]).Allocations.All(x=>!x.Matched),"reused allocation blocked");
foreach(var wrong in new[]{debit with { Ledger=69 },debit with { Branch="11005" },debit with {Year=3},
    debit with {Debit=12808},debit with {Valid=false},debit with {Day=day}})
    Check(!Audit([fd,sibling],[wrong,credit],[signed]).Allocations.First().Matched,"invalid voucher or direction blocked");
foreach(var changed in new[]{fd with {Closed=false},fd with {History="changed"},fd with {Principal=1},fd with {Clean=false}})
    Check(Audit([changed,sibling],[debit,credit],[signed]).Allocations.First().State=="stale","changed closure invalidates approval");
Check(Audit([fd,sibling],[debit,credit],[signed with {ReviewedBy=1}]).Allocations.First().State=="stale",
    "independent reviewer required");
Check(Audit([fd,sibling],[debit,credit],[signed with {Version="old"}]).Allocations.First().State=="stale",
    "old rule cannot approve");
Check(Audit([],[],[signed]).Issues.Count>0,"missing approved source detected");
var loanSource=fd with {Product="LOAN",Ledger=156,Calculated=11923,Paid=0,Amount=11923};
var dr=debit with {Debit=11923};
var cr=credit with {Credit=11923};
var collection=Audit([loanSource],[dr,cr]).Allocations.Single();
Check(Audit([loanSource],[dr,cr],[Sign(collection.Key,collection.Fingerprint,11923)]).Totals.Single()
    is {Raw:11923,Difference:-11923,Opening:0},"loan collection bridge is negative and creates no recovery");
var field=new LegacyField("LOAN",0,47,77,legacyDay,"intcoll_amt","25.000000001","frozen-source");
var fraction=Audit([],[],fields:[field]).Fields.Single();
var approval=Sign(fraction.Key,fraction.Fingerprint,25);
Check(fraction.State=="proposed" && fraction.Difference==-0.000000001m && fraction.AcceptedValue==fraction.Original,
    "threshold is per source and never automatic");
Check(Audit([],[],[approval],[field]).Fields.Single() is { State:"accepted",AcceptedValue:25,Original:25.000000001m },
    "reviewed source retains raw figure");
Check(Audit([],[],[approval],[field with {Original="25.0000000001"}]).Fields.Single().State=="stale",
    "changed source within tolerance blocked");
Check(Audit([],[],fields:[field with {Original="25.0000000011"},field with {RowId=78,Original="24.9999999989"}])
    .Fields.All(f=>f.State=="unresolved"),"above threshold cannot cancel");
Check(Audit([],[],fields:[field with {Day=day}]).Fields.Single().State=="unresolved","no tolerance on new ledger entries");
Check(Audit([],[],pins:[new(5,7,"total_demand","3.0000000001","3",false)],expected:1).Issues.Count>0 &&
    Audit([],[],expected:1).Issues.Count>0,"changed or missing demand pin blocks even with reference");
static void Phase93(DateOnly start)
{
    var k=new CutoverHead("LOAN",9,42,"penal");
    var rule=new ProductRule("1429","LOAN",3,"penal","receivable","collection-only",start,
        start.AddYears(1),"discontinued","rule",2,9,42,"historical dues");
    var old=start.AddDays(-10);
    DateTime At(DateOnly d)=>d.ToDateTime(TimeOnly.MinValue);
    var assessment=new Loan_Trn { Loan_Id=42,Trn_Id=44,Trn_Date=At(old),PICalc_Amt=210,PICalc_Date=At(old) };
    var movement=EcsOpeningPreparation.PenaltyRows([assessment]).Single();
    OpeningDraft Prepare(OpeningApproval? review,decimal assessed=210)=>EcsOpeningPreparation.Prepare("1429",start,6,k,
        [movement with {Calculated=assessed}],rule,review);
    var draft=Prepare(null);
    var signedAt=DateTimeOffset.UnixEpoch.AddDays(3);
    var input=JsonSerializer.SerializeToElement(new {product36500=0,boundary=new
        {date=old,meaning="contractual",exclusive=start,reference="source"}});
    var decision=new OpeningApproval("1429",start,k,draft.Fingerprint,210,210,old,0,0,input,
        [new(old,old.AddDays(1),old.AddDays(1),old.AddDays(2),210,"original")],"review",1,signedAt,2,signedAt.AddDays(1));
    var reviewed=Prepare(decision);
    Check(draft.Raw==210 && !draft.Prepared && reviewed.Prepared && reviewed.Overdue==210 && reviewed.Unreleased==0,
        "review dates and split retained for historical dues");
    Check(!Prepare(decision with {Preparer=2}).Prepared && !Prepare(decision with {Branch="11005"}).Prepared,
        "independent branch review required");
    Check(!Prepare(decision,209).Prepared && !Prepare(decision,-1).Prepared &&
        !Prepare(decision with {Due=0}).Prepared,"changed amount, credit or missing due blocks collection");
    Check(!Prepare(decision with {Portions=[decision.Portions[0] with {Amount=100},
        decision.Portions[0] with {Amount=110,Reference="other"}]}).Prepared,"overlapping historical periods rejected");
    var stream=reviewed.Coverage!;
    // Simulate the generated identifiers assigned by a separate import.
    stream.Stream_Id=13;
    reviewed.Events.Single().Stream_Id=13;
    reviewed.Events.Single().Event_Id=14;
    var account=new DailyLoanAccount(new() {BrCode="1429",Loan_Id=42,Mem_Id=9,Scheme_Id=3,FirstInt_DueDate=At(old)},
        new(){Scheme_Id=3,PI_Application=1,Int_Application=1,Int_Frequency=1},false,null)
        { CollectionRule=rule,OrdinaryExempt=true };
    var receipt=new Loan_Trn {Loan_Id=42,Trn_Id=45,Trn_Status="R",Trn_Date=At(start),PIColl_Amt=100};
    EcsDailyLoanInterestHandler.LoanPlan Run(List<Loan_Trn> txs,List<EcsInterestAllocation> applied)
    {
        var book=new DailyLoanBook([account],txs.ToLookup(t=>t.Loan_Id),Array.Empty<Loan_Roi>().ToLookup(x=>x.Loan_Id),
            new[]{stream}.ToLookup(x=>x.Account_Id),reviewed.Events.ToLookup(x=>x.Stream_Id),applied.ToLookup(x=>x.Stream_Id));
        return EcsDailyLoanInterestHandler.Plan(account,book,new Dictionary<string,EcsInterestCoverage>{{"penal",stream}},
            start,start.AddDays(1),new(){BrCode="1429",YrId=6,Created_By=2},start);
    }
    var plan=Run([assessment,receipt],[]);
    var allocation=plan.Settlements.Single().Allocation;
    allocation.Allocation_Id=17;
    Check(plan.Events.Count==0 && allocation.Amount==100 && allocation.Due_Date==old.AddDays(1) &&
        Run([assessment,receipt],[allocation]).Settlements.Count==0,"collection-only receipt allocated once without new earnings");
    var periods=EcsDailyLoanInterest.Periods(reviewed.Events,[allocation],start);
    Check(EcsDailyLoanInterest.Balance(periods,start).Due==110 &&
        EcsRecoveryInterest.Eligible(reviewed.Events,[allocation],new(),stream.Stream_Id,start,start).Single().Unpaid==110,
        "remaining penalty due 110 after 100 receipt");
    var reversal=new EcsInterestAllocation { Kind="reversal",Reverses=17,Effective_Date=start };
    Check(EcsDailyLoanInterest.Periods(reviewed.Events,[allocation,reversal],start).Single().Unpaid==210,
        "reversal restores historical due");
    receipt.PIColl_Amt=211;
    Reject(()=>Run([assessment,receipt],[]),"excess historical collection blocked");
    receipt.PIColl_Amt=100;
    receipt.PICalc_Amt=1;
    Reject(()=>Run([assessment,receipt],[]),"fresh penalty blocked");
    var prior=new AccountingMovement("LOAN",9,42,"principal",55,old,6,100,11,0,900,false,false);
    var fix=prior with {Id=56,Day=old.AddDays(1),Voucher=101,Increase=900,Decrease=0};
    var head=k with {Head="principal"};
    var resolution=new AccountingResolution("1429",start,head,EcsAccountingReview.Fingerprint("1429",head,[prior]),
        -900,56,101,1,"refund","original","correction",1,signedAt,2,signedAt.AddDays(1));
    var leg=new LegacyLeg("1429",101,6,fix.Day,1,11,900,0,true);
    var opposite=leg with {LegId=2,Ledger=12,Debit=0,Credit=900};
    bool Verified(AccountingResolution d,LegacyLeg line)
    {
        var report=new EcsAccountingReview("1429",start);
        report.Evaluate([prior,fix],[d],[line,opposite],[]);
        return report.Issues.Count==0 && report.Cases.Single().State=="corrected";
    }
    Check(Verified(resolution,leg) && !Verified(resolution,leg with {Ledger=10}) &&
        !Verified(resolution,leg with {Valid=false}) && !Verified(resolution with {Reviewer=1},leg),
        "correction requires signed source balance and verified correcting leg");
}
Phase93(day);
if (!args.Contains("--ecs-test")) return;

var cs = new NpgsqlConnectionStringBuilder
{
    Host="localhost", Database="ecs_test", Username=Environment.GetEnvironmentVariable("PGUSER"),
    Port=int.Parse(Environment.GetEnvironmentVariable("PGPORT") ?? "5432"),
    Password=Environment.GetEnvironmentVariable("PGPASSWORD"), Pooling=false,
    Options="-c default_transaction_read_only=on", CommandTimeout=120
};
await using var db = new CSISContext(new DbContextOptionsBuilder<CSISContext>().UseNpgsql(cs.ConnectionString).Options);
await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
await db.Database.ExecuteSqlRawAsync("SET TRANSACTION READ ONLY");
Check(await db.Database.SqlQueryRaw<bool>("select current_database()='ecs_test' and current_setting('transaction_read_only')='on' as \"Value\"").SingleAsync(),
    "ecs_test read-only connection");
var work = new UnitOfWork(db);
foreach(var branch in new[]{"11005","1429"})
{

    var report=await new EcsCutoverHandler(work).InspectAsync(branch);
    bool first=branch=="11005";
    var accounting=report.Accounting!;
    Check(report.Preparation.Count==report.RequiredStreams && report.Preparation.All(x=>!x.Prepared) &&
        report.CollectionOnly==0,$"{branch} all opening candidates prepared without inferring sign-off");
    foreach(var g in accounting.Cases.GroupBy(x=>(x.Key.Product,x.Key.Head,x.Action)))
        Console.WriteLine($"{branch} accounting {g.Key} cases={g.Count()} balance={g.Sum(x=>x.Balance)}");
    var credits=accounting.Cases.Where(x=>x.Action=="investigate-credit").ToList();
    Check(credits.Where(x=>x.Key.Product=="D" && x.Key.Head=="penal").Sum(x=>x.Balance)==(first?-11:-3),
        $"{branch} deposit penalty credits remain separate");
    if(first)
    {
        Check(credits.Where(x=>x.Key.Product=="LOAN" && x.Key.Head=="ordinary").Sum(x=>x.Balance)==-15214 &&
            credits.Where(x=>x.Key.Product=="LOAN" && x.Key.Head=="principal").Sum(x=>x.Balance)==-16400 &&
            credits.Single(x=>x.Key.Account==110050000796L && x.Key.Head=="principal").Balance==-900,
            "loan credits include standalone principal difference");
        Check(accounting.Cases.Where(x=>x.Action=="verify-entitlement").Sum(x=>x.Balance)==-18198,
            "thrift credits require entitlement review");
        Check(accounting.Cases.Where(x=>x.Action=="verify-historical-dues").Sum(x=>x.Balance)==214 &&
            credits.Single(x=>x.Key.Product=="LOAN" && x.Key.Head=="penal").Balance==-1,
            "positive historical penalties separate from credit");
    }
    else
    {
        var transfers=accounting.Cases.Where(x=>x.Action=="trace-transfer").ToList();
        Check(transfers.Where(x=>x.Key.Head=="principal").Sum(x=>x.Balance)==1692 &&
            transfers.Where(x=>x.Key.Head=="ordinary").Sum(x=>x.Balance)==52,
            "inactive savings principal and interest require transfer evidence");
    }
    var audit=report.Reconciliation!;
    foreach(var batch in audit.Allocations.GroupBy(a=>a.Source.Product))
        Console.WriteLine($"{branch} {batch.Key} allocations={batch.Count()} groups={batch.Select(a=>a.Source.Voucher).Distinct().Count()} matched={batch.Count(a=>a.Matched)} eligible={batch.Count(a=>a.State=="proposed")} raw={batch.Sum(a=>a.Raw)}");
    foreach(var g in audit.Fields.GroupBy(f=>f.Source.Field))
        Console.WriteLine($"{branch} {g.Key} sources={g.Count()} proposed={g.Count(f=>f.State=="proposed")}");
    if(!first)
    {
        var rd=audit.Allocations.Where(x=>x.Source.Product=="RD").ToList();
        Check(rd.Count==331 && rd.Select(x=>x.Source.Voucher).Distinct().Count()==89 &&
            rd.All(x=>x.Matched && x.Raw==-x.Source.Amount) && rd.Sum(x=>x.Source.Amount)==809229,
            "331 RD source payments agree with 89 voucher groups");
        var shared=audit.Allocations.Where(x=>x.Source.Voucher==14290000549L).ToList();
        Check(shared.Count==2 && shared.All(x=>x.Matched && x.GroupAmount==12809) &&
            shared.Single(x=>x.Source.Account==14290000047L).Raw==-9518 &&
            shared.Single(x=>x.Source.Account==14290000112L).Raw==0,"FD voucher includes balanced sibling");
        Check(audit.Allocations.Single(x=>x.Source.Product=="LOAN" && x.Source.Account==14290001338L)
            is { Matched:true,Raw:11923,Opening:11923,Source.Voucher:14290000957L },"FD loan credit needs approval");
        var thrift=audit.Balances.Where(x=>x.Product=="D" && x.Raw<0 && x.Raw> -0.01m).ToList();
        Check(thrift.Count==10 && thrift.Sum(x=>x.Raw)==-0.000000000059m && thrift.All(t=>t.Opening==t.Raw),
            "ten thrift residues retain all source receipts and payments");
        Check(audit.Fields.Count==108 && audit.Balances.Count(x=>x.Head=="ordinary" && x.Raw<0 && x.Raw> -0.01m)==4,
            "four micro credits and fractional principal sources preserved");
    }
    if(args.Contains("--repeat"))
    {
        var again=await new EcsCutoverHandler(work).InspectAsync(branch);
        Check(JsonSerializer.Serialize(audit)==JsonSerializer.Serialize(again.Reconciliation) &&
            JsonSerializer.Serialize(accounting)==JsonSerializer.Serialize(again.Accounting) &&
            JsonSerializer.Serialize(report.Preparation)==JsonSerializer.Serialize(again.Preparation),
            $"{branch} repeated reconciliation agrees");
    }
    Check(audit.Pins.Count==(first?0:121) && audit.Pins.All(p=>p.Valid) &&
        audit.Pins.Select(p=>p.Detail).Distinct().Count()==(first?0:74) &&
        audit.Pins.Select(p=>p.Demand).Distinct().Count()==(first?0:25),$"{branch} frozen demand fields verified");
    Check(audit.Allocations.All(a=>a.State!="accepted") && audit.Fields.All(f=>f.State!="accepted"),
        $"{branch} no inferred legacy adjustments");
    Check(report.ApprovedExclusions==0 && report.Inventory.Select(x=>x.Key).Distinct().Count()==report.Inventory.Count &&
        report.RequiredStreams==(first?12863:14565),$"{branch} unique provisional heads without inferred exclusions");
    Check(report.Inventory.Count(x=>x.Reasons.Contains("interest-mapping"))==(first?1152:19) &&
        report.Inventory.Count(x=>x.Reasons.Contains("zero-rate-review"))==(first?1153:19),
        $"{branch} zero-rate reviews distinct from missing mappings");
    var outside=report.Inventory.Where(x=>x.Reasons.Contains("outside-inventory")).ToList();
    Check(first ? outside.Count==4 && outside.All(x=>x.Reasons.Contains("penal-rule-review")) &&
        outside.Select(x=>x.Balance).Order().SequenceEqual(new decimal[]{-1,1,3,210}) : outside.Count==333,
        $"{branch} unresolved signed balances counted once");
    var target=report.Target!.Masters.Single();
    Check(target.Id==(first?110050000156L:14290000097L) && target.Status=="posted legacy" &&
        target.SavedOffices.Count==(first?0:3) && target.PendingOffices.Count==(first?3:6) &&
        target.Vouchers.Count==(first?0:3) && target.MissingVouchers.Count==0,$"{branch} collision and voucher trace");
    Check(!report.Ready && report.Blockers.Count>0,$"{branch} readiness blocked");
    Check(report.Openings.Count>0 && report.Openings.Select(x=>x.Key).Distinct().Count()==report.Openings.Count,
        $"{branch} independent opening inventory");
    Console.WriteLine($"{branch} candidate={report.Candidate:yyyy-MM-dd} open={report.Open} precision={report.PrecisionRows} heads={report.Openings.Count} matched={report.Openings.Count(x=>x.Matched)} planned={report.Planned.Count} errors={report.Blockers.Count} ms={report.Milliseconds}");
    foreach(var g in report.Openings.GroupBy(x=>(x.Key.Product,x.Key.Head)))
        Console.WriteLine($"{g.Key} heads={g.Count()} calculated={g.Sum(x=>x.Calculated)} paid={g.Sum(x=>x.Paid)} ledger={g.Sum(x=>x.Ledger)} credits={g.Count(x=>x.Ledger<0)}");
    Console.WriteLine($"streams={report.RequiredStreams} candidates={report.Inventory.Count(x=>x.Reasons.Contains("zero-rate-review"))} approved exclusions={report.ApprovedExclusions} unresolved={report.Unresolved}");
    foreach(var w in report.Windows.Where(x=>x.Historical!=null))
    {
        var h=w.Historical!;
        Console.WriteLine($"{w.Name} demand {h.DemandId} gross={h.Gross} excluded={h.Excluded} salary={h.Salary} advances={h.Advances} excess={h.Excess} recovery={h.Collected} vouchers={h.Vouchers.Count} stopped zeros={h.StoppedZero} errors={h.Issues.Count} {h.Issues.FirstOrDefault()}");
    }
    foreach(var m in report.Target!.Masters)
        Console.WriteLine($"target {m.Id} {m.Status} saved={m.SavedOffices.Count} pending={m.PendingOffices.Count} D={m.DemandRows} R={m.Receipts} vouchers={m.Vouchers.Count}");
    Console.WriteLine($"mapping flags={report.Blockers.Count(x=>x.Contains("mapping"))} fractional heads={report.Openings.Count(x=>x.FractionalPaiseIds.Count>0)}");
    Console.WriteLine($"outside inventory={report.Inventory.Count(x=>x.Reasons.Contains("outside-inventory"))} deposit penalty balances={report.PenaltyBalances.Count}");
    var saved=report.Windows.Single(w=>w.Name==(first?"March":"month")).Historical!;
    Check(saved.Issues.Count==0 && saved.AdvanceRows==(first?1:14) && saved.Advances==(first?6889:96543) &&
        saved.Salary==(first?13955247:5298526) && saved.Excluded==(first?53859:18698) &&
        saved.UncollectedAdvances.Count==(first?0:4) && saved.StoppedZero==(first?0:2) &&
        saved.Collected==saved.Vouchers.Sum(v=>v.Receipts),$"{branch} historical salary and verified recovery controls");
    foreach(var msg in report.Blockers.Take(8)) Console.WriteLine(msg);
    foreach(var w in report.Windows)
        Console.WriteLine($"{w.Name} {w.Day:yyyy-MM-dd} [{w.Start:yyyy-MM-dd},{w.Exclusive:yyyy-MM-dd}) loans={w.Loans} ordinary={w.Ordinary} penalHeads={w.PenalHeads} penal={w.PenalAmount} terms={w.TermAccounts} members={w.MemberAccounts} payable={w.Payable} salaryControl={w.SalaryControl} issues={w.Issues.Count} {w.Issues.FirstOrDefault()}");
    Check(report.Windows.Count==4 && report.Windows.Any(w=>w.Loans>0),$"{branch} historical shadow calculations ran");
    Check(!await db.Ecs41Cutover.AnyAsync(x=>x.BrCode==branch && x.Enabled) && !db.ChangeTracker.HasChanges(),
        $"{branch} disabled and nothing staged");
    foreach(var w in report.Windows)
        Console.WriteLine($"{w.Name} loan exceptions={w.Issues.Count(x=>x.StartsWith("Loan "))}, term exceptions={w.Issues.Count(x=>x.StartsWith("Term "))}, member exceptions={w.Issues.Count(x=>x.StartsWith("Member "))}");
    if(args.Contains("--detail")) Console.WriteLine(JsonSerializer.Serialize(report));
}
await tx.RollbackAsync();

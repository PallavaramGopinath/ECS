#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/41a-recovery-checks.cs
// Optional --ecs-test uses local PGUSER, PGPASSWORD and PGPORT in a read-only transaction.
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Infin8.Coapp.Utility;
using static Infin8.Coapp.BusinessLogic.EcsRecoveryInterest;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}

static void Reject(Action action,string label)
{
    try { action(); }
    catch(EcsRecoveryException) { Check(true,label);return; }
    throw new Exception(label);
}

var due=new DateOnly(2026,12,5);
var date=due.ToDateTime(default);
var movements=new List<DebtorMovement>{new(5,33,date.AddDays(-9),500),new(5,33,date.AddDays(-3),-200)};
var cap=DebtorCap(500,date,movements);
Check(cap==300,"T12 verified balance");
var s=new Mem_Demand {Demand_Type="S",Debtor_Led_Id=33,Ecs41_Debtor_Total=500,Debtor_Arrear=100,Debtor_Current=400,Debtor_Total=500};
EcsDemandAppropriator.Revise(s,new(DueTo:(double)cap));
EcsPriorityHead[] order=[new(1,"DTO",0,0,33),new(2,"DTO",0,0,0),new(3,"DBY",0,0,44)];
EcsDemandAppropriator.Result Split(double cash)=>EcsDemandAppropriator.Appropriate(cash,[s],
    new Dictionary<decimal,EcsAppropriationLoan>(),[],order,0,t=>new(){Demand_Type=t});
var full=Split(500);
Check(s.Debtor_Total==500 && s.Debtor_Arrear_Collection==100 && s.Debtor_Current_Collection==200 &&
    full.NewLines.Single() is {Creditor_Collection:200,Creditor_Led_Id:44},"T12 debtor 300 and excess 200 once");
Check(Split(250).NewLines.Count==0 && s.Total_Collection==250,"T12 remittance 250 leaves 50 owed");
movements.Add(new(5,33,date.AddDays(1),-125.32m));
movements.Add(new(5,33,date.AddDays(2),500));
Check(DebtorCap(500,date,movements)==174.68m,"T26 later receipt limits Checker allocation despite later payment");
Check(DebtorCap(120.37m,date,movements)==120.37m && DebtorCap(500,date,[])==0,"T13 request and nonpositive caps");
Reject(()=>DebtorCap(100.001m,date,movements),"invalid debtor precision");
var projection=new Ecs41Projection{BrCode="1429",Stream_Id=1,Period_Start=due.AddDays(-4),Due_Date=due,Estimate=40};
EcsInterestEvent Earn(long id,int start,int end,decimal amount)=>new()
{
    BrCode="1429",Event_Id=id,Stream_Id=1,Head="ordinary",Kind="earning",BusinessDate=due.AddDays(end-1),
    Period_Start=due.AddDays(start),Period_End=due.AddDays(end),Due_Date=due,Overdue_Date=due.AddDays(1),Amount=amount
};
var next=Earn(3,0,2,50);
next.Due_Date=next.Overdue_Date=due.AddMonths(1);
EcsInterestEvent[] past=[Earn(1,-34,-4,300),Earn(2,-4,0,25),next];
var parts=Eligible(past,[],new(),1,due.AddDays(3),due);
var line=new Mem_Demand{Demand_Type="L",Loan_Id=17,Loan_Int_Current=340,Total_Demand=340};
ReviseLoan(line,1000,due,parts);
Check(Actual(projection,past)==25 && line.Loan_Int_Current2==325 && line.Total_Demand==340,"T17 actual 25 replaces projected 40, future interest excluded");
var split=EcsDemandAppropriator.Appropriate(340,[line],new Dictionary<decimal,EcsAppropriationLoan>{{17,new(17,4,date,1000)}},
    [],[new(1,"LI",4,0,0),order.Last()],0,t=>new(){Demand_Type=t});
Check(split.NewLines.Single().Creditor_Collection==15 && line.Total_Collection==325,"T17 true excess 15");
var receipt=new Loan_Trn{Trn_Id=101,Trn_Date=date,Trn_Status="R",IntColl_Amt=315};
var paid=Allocate(receipt,parts).ToList();
Check(paid.Count==2 && paid[0].Amount==300 && Eligible(past,paid,new(),1,due,due).Single().Unpaid==10,"settlements once, oldest first");
var correction=Earn(4,-4,0,-5);
correction.Kind="correction"; correction.Corrects=2;
Check(Actual(projection,past.Append(correction))==20,"T28 approved correction affects actual only");
ReviseLoan(line,0,due,[]);
Check(line.Total_Demand2==0,"T26 closed loan has no revised demand");
Check(Effective(due,null,[new(){Trn_Date=date.AddDays(2),Trn_Status="A"}],due.AddDays(3))==due,"T28 daily entry does not move receipt");
Reject(()=>CheckBackdate(new(due,1,0,2,3,10,10),[new(){Trn_Date=date.AddDays(-30),Trn_Status="I",Disb_Amt=10000}],
    [],new(){Trn_Date=date,Trn_Status="R",PrlColl_Amt=500},due.AddDays(3),[]),"T28 backdated principal needs correction");

var arrears=Earn(5,-60,-34,18);
arrears.Due_Date=arrears.Overdue_Date=due.AddMonths(-1);
var penalty=Earn(6,-4,0,7);
penalty.Head="penal"; penalty.Stream_Id=2;
var mixed=Eligible(past.Append(arrears),[],new(),1,due,due);
mixed.AddRange(Eligible([penalty],[],new(),2,due,due));
ReviseLoan(line,1000,due,mixed);
Check(line.Loan_Int_Arrear2==18 && line.Loan_Int_Current2==325 && line.Loan_PI_Current2==7,"arrears, current and penalty remain separate");
var gap=new EcsDailyLoanInterestHandler.LoanPlan();
gap.Events.Add(past[1]);
Check(Eligible([past[0]],[],gap,1,due,due).Sum(p=>p.Unpaid)==325,"receipt gap included once");
Check(Effective(due,null,[new(){Trn_Date=date.AddDays(1),Trn_Status="R",PrlColl_Amt=50}],due.AddDays(2))==due.AddDays(1),
    "verified receipt moves effective date");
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
    var asOf=await db.Business_Day.Where(b=>b.BrCode==branch && !b.Calendar_Delete && b.Calendar_Status=="E").MaxAsync(b=>b.Calendar_Date);
    Check(!await db.Ecs41Cutover.AnyAsync(c=>c.BrCode==branch && c.Enabled),$"{branch} disabled");
    var master=(await work.EcsDemand.GetLiveMastersAsync(branch,1)).Single();
    var offices=await db.Mem_Demand_Status.AsNoTracking().Where(o=>o.BrCode==branch && o.Demand_Id==master.Demand_Id &&
        o.is_Active && !o.Is_Recovery_Saved).ToListAsync();
    var lines=new List<Mem_Demand>();
    foreach(var o in offices) lines.AddRange(await work.EcsRecovery.GetOfficeLinesAsync(master.Demand_Id,o.Office_Id,branch,false));
    Check(lines.Count>0 && lines.All(l=>l.BrCode==branch && l.Demand_Id==master.Demand_Id) &&
        (await work.EcsRecovery.GetPrioritiesAsync(branch)).Count>0,$"{branch} {offices.Count} pending offices, {lines.Count} lines and priorities");
    var detail=await new EcsRecoveryHandler(work).GetOfficeAsync(master.Demand_Id,offices[0].Office_Id,new EcsUserContextVM
        {BrCode=branch,CurrentDate=asOf});
    Check(detail!=null && detail.Members.Count>0 && detail.DueDate==master.DemandDate,$"{branch} recovery handler reads pending office");
    var ids=lines.Where(l=>l.Demand_Type=="L").Select(l=>l.Loan_Id).Distinct().Take(10).ToArray();
    var book=await work.DailyLoanInterest.ReadAsync(branch,DateOnly.FromDateTime(asOf),onlyLoans:ids);
    Check(book.Accounts.Count>0 && book.Accounts.All(a=>a.Loan.BrCode==branch && ids.Contains(a.Loan.Loan_Id)),$"{branch} scoped loan history");
    var repo=work.RecoveryInterest;
    Check((await repo.ProjectionsAsync(branch,master.Demand_Id)).Count==0 && (await repo.LinksAsync(branch,master.Demand_Id)).Count==0,
        $"{branch} legacy demand has no 41a projection or debtor links");
    var cash=await db.Mem_Trn.AsNoTracking().Where(t=>t.BrCode==branch && t.Trn_Type==1 && !t.MemTrn_Delete &&
        t.Voc_Status=="V" && (t.Pmt_Amt!=0 || t.Rpt_Amt!=0)).Select(t=>new{t.Mem_Id,t.Led_Id,t.Pmt_Amt,t.Rpt_Amt}).ToListAsync();
    var sample=cash.Select(t=>t.Mem_Id).Distinct().Take(20).ToArray();
    var ledgers=cash.Select(t=>t.Led_Id).Distinct().ToArray();
    var moves=await repo.DebtorsAsync(branch,sample,ledgers);
    var expected=cash.Where(t=>sample.Contains(t.Mem_Id)).GroupBy(t=>(t.Mem_Id,t.Led_Id));
    Check(expected.All(g=>g.Sum(t=>(decimal)t.Pmt_Amt-(decimal)t.Rpt_Amt)==moves.Where(m=>(m.Member,m.Ledger)==g.Key).Sum(m=>m.Net))
        && moves.Any()==cash.Any(),$"{branch} {moves.Count} daily debtor movements match verified payments less receipts");
}
await tx.RollbackAsync();

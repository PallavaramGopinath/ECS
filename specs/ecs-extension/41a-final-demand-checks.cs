#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/41a-final-demand-checks.cs
// Optional --ecs-test uses local PGUSER, PGPASSWORD and PGPORT in a read-only transaction.
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Infin8.Coapp.Utility;
using static Infin8.Coapp.BusinessLogic.EcsDemandHandler;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}

static void Reject(Action action,string label)
{
    try { action(); }
    catch(InvalidOperationException) { Check(true,label);return; }
    throw new Exception(label);
}

var day=new DateTime(2026,11,30);
var due=new DateOnly(2026,12,1);
var first=due.ToDateTime(TimeOnly.MinValue);
Mem_Demand_Master prior=new() {Demand_Id=1,DemandDate=first.AddMonths(-1),NextDemandDate=first,
    IsDemandUpdated=true,IsRecoveryUpdated=true};
Mem_Demand_Master preliminary=new() {Demand_Id=2,DemandDate=first,NextDemandDate=first.AddMonths(1),Ecs41_Origin="preliminary"};
Check(EcsFinalDemandRepository.Resolve(day,[prior,preliminary],[])==new DemandPeriod(first,first.AddMonths(1),2),
    "Preliminary does not advance the schedule");
Check(EcsFinalDemandRepository.Resolve(day,[],[]).Due==first,"First demand defaults to next month");
Check(EcsFinalDemandRepository.Resolve(first.AddDays(30),[prior],[new(){Due_Date=due,Next_Date=due.AddMonths(1)}]).Due==first.AddMonths(1),
    "Completed zero period advances schedule");
Reject(()=>EcsFinalDemandRepository.Resolve(day,[prior,preliminary,preliminary],[]),"Duplicate active preliminary blocked");
Reject(()=>EcsFinalDemandRepository.Resolve(day.AddMonths(1),[prior],[]),"Schedule gap blocked");
preliminary.IsDemandUpdated=true;
Reject(()=>EcsFinalDemandRepository.Resolve(day,[prior,preliminary],[]),"Posted target blocked");
var loan=new EcsDemandLoan(1,2,1,2,2,0,5000,24,first,10,3,
    [new(day,"I",day,100000,0,0,0,0,null,0,0,null)],[]);
var current=new LoanInterestPeriod(due,due.AddDays(1),800,200);
var figures=Figures(loan,due,[current,new(due.AddMonths(-1),due,150,0),new(due.AddMonths(1),due.AddMonths(2),500,0)],
    [new(due,due.AddDays(1),30,0)]);
Check(figures is { PrlCurrent:4200,IntCurrent:600,IntArrear:150,PiCurrent:30,Total:4980 },
    "EMI uses full current interest, settles once, excludes future earnings");
Check(Unrecorded(20,20)==0 && Unrecorded(2000,1000)==1000,"No duplicate penalty or prior RD instalment");
Mem_Demand Debtor(double amount) => new() {Mem_Id=12,Debtor_Led_Id=33,Is_Active=true,Demand_Type="S",
    Debtor_Current=amount,Debtor_Total=amount,Total_Demand=amount,Ecs41_Debtor_Total=(decimal)amount};
var saved=Debtor(500.37);
saved.Debtor_Arrear=100;
saved.Debtor_Current=400.37;
var deleted=Debtor(700);
deleted.Is_Active=false;
Check(Sundry([saved,deleted]).Single().Ecs41_Debtor_Total==500.37m && !Sundry([Debtor(0)]).Any() && !Sundry([]).Any(),
    "Exact paise and split retained, deleted, zero and absent lines omitted");
Reject(()=>Sundry([saved,saved]),"Duplicate debtor rejected");
Reject(()=>Sundry([Debtor(-1)]),"Negative debtor rejected");
Reject(()=>Sundry([Debtor(1.001)]),"Sub-paise request rejected");
saved.BrCode="1429";
saved.Demand_Id=14290000100;
saved.Stop_Demand=true;
var master=new Mem_Demand_Master {BrCode="1429",Demand_Id=saved.Demand_Id,Ecs41_Origin="final",
    DemandDate=new DateTime(2027,4,1),DemandCalculationDate=new DateTime(2027,3,30),Yr_Id=2026,Usr_Id=23};
var entry=SundryEntry(master,saved,2027);
Check(entry is {Trn_Type:1,Status:"D",Voc_Status:"V",Demand_Amt:500.37m,Rpt_Amt:0,Pmt_Amt:0,Mem_Id:12,Led_Id:33,Yr_Id:2027}
    && entry.Trn_Date==master.DemandDate && entry.Voc_Id==BranchScopedId.Floor("1429"),
    "April demand-only transaction, no cash or voucher");
Check(500-200+entry.Pmt_Amt-entry.Rpt_Amt==300,"Intervening receipt preserved");
Check(Totals([saved])==(500.37m,500.37m,0m) && Totals([])==(0m,0m,0m),
    "All stopped is distinct from verified zero");
var contribution=new Mem_Demand{Demand_Type="D",Deposit_Current=1000,Deposit_PI_Current=20,Total_Demand=1020};
Check(Totals([saved,contribution])==(1520.37m,500.37m,1020m),"Salary plus exclusions reconciles");
contribution.Total_Demand=1000;
Reject(()=>Totals([contribution]),"Inconsistent posting total rejected");
master.BrCode="11005";
Reject(()=>SundryEntry(master,saved,2027),"Cross-branch posting blocked");
saved.Debtor_Current=300.37;
Reject(()=>Sundry([saved]),"Inconsistent component sum rejected");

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
    var target=new DateTime(asOf.Year,asOf.Month,1).AddMonths(1);
    Check(!await db.Ecs41Cutover.AnyAsync(c=>c.BrCode==branch && c.Enabled),$"{branch} disabled");
    var live=await work.EcsDemand.GetLiveMastersAsync(branch,int.MaxValue);
    var existing=live.Single(m=>m.DemandDate==target);
    Check(existing.IsDemandUpdated && !existing.IsRecoveryUpdated,$"{branch} legacy posted target {target:yyyy-MM-dd} pending recovery");
    try { await work.FinalDemand.PeriodAsync(branch,asOf,true); throw new Exception("Posted target accepted"); }
    catch(InvalidOperationException ex) when(ex.Message.Contains(existing.Demand_Id.ToString()))
    { Check(true,$"{branch} posted target blocked"); }
    var statuses=await db.Mem_Demand_Status.AsNoTracking().Where(o=>o.BrCode==branch && o.Demand_Id==existing.Demand_Id && o.is_Active).ToListAsync();
    var lines=await work.EcsDemand.GetLinesAsync(existing.Demand_Id,branch,false);
    var penalties=await work.FinalDemand.PenaltiesAsync(branch,target);
    var year=await work.FinalDemand.YearAsync(branch,target);
    var rd=await work.EcsDemand.GetOpenRdsAsync(branch,target,null,asOf);
    var summary=await work.FinalDemand.SummaryAsync(branch,asOf,year,0,true);
    Check(summary.Cutoff==DateOnly.FromDateTime(target) && year>0 && lines.Count>0 && statuses.Count>0 &&
        rd.All(x=>x.ValueDate<=asOf),$"{branch} year and close boundary, {lines.Count} details, {statuses.Count} offices, {rd.Count} RD inputs");
    var s=lines.Where(l=>l.Demand_Type=="S").ToList();
    Console.WriteLine($"{branch} target sundry lines {s.Count}, unsaved offices {statuses.Count(x=>!x.Is_Recovery_Saved)}");
    Check(!db.ChangeTracker.HasChanges() && !await db.EcsDayEndSummary.AnyAsync(x=>x.BrCode==branch),
        $"{branch} no staged writes or 41a closes");
}
await tx.RollbackAsync();

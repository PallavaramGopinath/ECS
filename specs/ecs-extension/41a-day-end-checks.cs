#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/41a-day-end-checks.cs
// Optional --ecs-test uses local PGUSER, PGPASSWORD and PGPORT in a read-only transaction.
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Infin8.Coapp.Utility;
using static Infin8.Coapp.BusinessLogic.CalendarHandler;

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

var day=new DateTime(2027,3,30);
var process=new DtoDayProcess { BrCode="1429",Created_By=77,YrId=26,ProcessDate=day };
Business_Day Calendar(int offset,string status)=>new() {BrCode="1429",Calendar_Date=day.AddDays(offset),Yr_Id=26,Calendar_Status=status};
Check(ValidateCalendar(process,[Calendar(0,"B"),Calendar(1,"H")]),"March holiday cutoff");
Check(!ValidateCalendar(process,[Calendar(0,"B"),Calendar(1,"N")]),"ordinary business day");
Reject(()=>ValidateCalendar(process,[Calendar(0,"B")]),"missing calendar day");
Reject(()=>ValidateCalendar(process,[Calendar(0,"E"),Calendar(1,"H")]),"closed without completion");
Reject(()=>ValidateCalendar(process,[Calendar(0,"B"),Calendar(1,"B")]),"duplicate open days");
var facts=new DayEndFacts("1429",day,26,77,day.AddDays(1),true,true,day.AddDays(2),100,5,1,"1/B,2/H",27);
var tokens=new DayEndConfirmations();
var token=tokens.Issue(facts,day);
Check(Enumerable.Range(0,12).AsParallel().Count(i=>tokens.Consume(token,facts,day))==1,"only one concurrent Continue");
Check(!tokens.Consume(tokens.Issue(facts,day),facts,day.AddMinutes(5)),"expired preview");
foreach(var changed in new[]{facts with{Branch="11005"},facts with{Operator=78},facts with{Version=6},
    facts with{DueYear=28},facts with{CalendarRevision="changed"}})
{
    token=tokens.Issue(facts,day);
    Check(!tokens.Consume(token,changed,day) && !tokens.Consume(token,facts,day),"stale confirmation consumed");
}
CloseStaging Batch(string m,string d)=>new(
    [new(){Staging_Id=1,BrCode="1429",Staging_Status=m,Created_Date=day,Voc_Id=100}],
    [new(){Id=5,BrCode="1429",Staging_Id=1,Staging_Status=d,Created_Date=day,Payment_Amount=1000,Voc_Id=100}],
    [100],[]);
Check(Blockers(new([],[],[],[])).Count==0,"empty staging eligible");
Check(Blockers(Batch("V","V")).Count==0,"verified payment");
foreach(var status in new[]{"I","M","?","R"})
    Check(Blockers(Batch(status,status)).Count>0,$"block {status} with voucher");
Check(Blockers(Batch("V","M")).Count>0,"mismatch");
Check(Blockers(Batch("R","R") with {Vouchers=[]}).Count==0,"rejected without voucher");
Check(Blockers(Batch("V","V") with {Masters=[]}).Count>0,"orphan detail");
Check(Blockers(Batch("V","V") with {Vouchers=[]}).Count>0,"missing posting");
Check(Blockers(Batch("V","V") with {Issues=["pending sanction"]}).Count>0,"independent approval");

Check(new LoanYearBalance("ordinary",150,100,-5,100,145).Balanced,"annual opening plus movement");
Check(!new LoanYearBalance("penal",10,20,0,1,30).Balanced,"annual mismatch rejected");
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
    Check(!await db.Ecs41Cutover.AnyAsync(c=>c.BrCode==branch && c.Enabled),$"{branch} disabled");
    var open=await work.MemberDepositPayment.GetBusinessDayAsync(branch);
    var asOf=open?.Calendar_Date ?? await db.Business_Day.Where(b=>b.BrCode==branch && !b.Calendar_Delete && b.Calendar_Status=="E").MaxAsync(b=>b.Calendar_Date);
    var repo=work.FinalDemand;
    var calendar=await repo.CalendarAsync(branch,asOf);
    Check(calendar.Count>0 && calendar.All(c=>c.BrCode==branch),$"{branch} calendar {asOf:d}");
    if (open!=null) ValidateCalendar(new(){BrCode=branch,ProcessDate=asOf,YrId=open.Yr_Id,Created_By=1},calendar);
    var checkDate=new DateTime(asOf.Year,3,31);
    Check((await repo.LoanYearAsync(branch,checkDate)).Count==0,$"{branch} no activated loan streams");
    var staging=await repo.StagingAsync(branch,asOf);
    var issues=Blockers(staging);
    Check(staging.Masters.All(m=>m.BrCode==branch && m.Created_Date.Date<=asOf) &&
        staging.Details.All(d=>d.BrCode==branch),$"{branch} masters {staging.Masters.Count}, details {staging.Details.Count}, blockers {issues.Count}");
    foreach(var issue in issues.Take(4)) Console.WriteLine(issue);
    Check(await repo.CompletedAsync(branch,DateOnly.FromDateTime(asOf))==null,$"{branch} no 41a completion");
    Check(!db.ChangeTracker.HasChanges(),$"{branch} no staged changes");
}
// Exercise the production DP lock on disposable identifiers only.
var key="day-end-check-"+Guid.NewGuid().ToString("N");
await work.MemberDepositPayment.LockAsync(key);
await using var other=new NpgsqlConnection(cs.ConnectionString);
await other.OpenAsync();
await using var second=await other.BeginTransactionAsync();
async Task<bool> TryLock(string id)
{
    await using var cmd=new NpgsqlCommand("select pg_try_advisory_xact_lock(hashtextextended(@key,0))",other,second);
    cmd.Parameters.AddWithValue("key","DP:"+id);
    return (bool)(await cmd.ExecuteScalarAsync())!;
}
Check(!await TryLock(key),"second close cannot take same lock");
Check(await TryLock(key+"-other"),"independent branch lock");
await tx.RollbackAsync();
Check(await TryLock(key),"rollback releases lock for retry");
await second.RollbackAsync();

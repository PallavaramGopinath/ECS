#:project ../../Infin8.Coapp.BusinessLogic/Infin8.Coapp.BusinessLogic.csproj
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/41a-deposit-interest-checks.cs
// Optional --ecs-test uses local PGUSER, PGPASSWORD and PGPORT in a read-only transaction.
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Infin8.Coapp.Utility;
using static Infin8.Coapp.BusinessLogic.EcsDailyDepositInterest;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}

var start = new DateOnly(2026,4,1);
var july = start.AddMonths(3);
DateTime At(DateOnly d) => d.ToDateTime(TimeOnly.MinValue);
EcsInterestCoverage Opening(DateOnly d) => new() { Anchor_Date=d, First_Uncovered=d, Opening_Date=d };
var fd = new TermDeposit_Master { ValueDate=At(start), MaturityDate=At(start.AddYears(1)),
    DepositAmount=100000, RateOfInterest=8, MaturityAmount=108000, InterestPayableFrequency=3, PeriodInMonths=12 };
var running = Opening(start);
decimal sum = 0;
for(var date=start; date<july; date=date.AddDays(1))
{
    var step=Term(fd,"F",false,[],running,date.AddDays(1),[]).Single();
    sum+=step.Amount;
    running.Posted_Target=step.Target;
    running.First_Uncovered=step.End;
    if(step.Due!=july || Position(fd,"F",date,sum,0).Due!=0) throw new Exception("Early FD payment");
}
Check(sum==2000 && Term(fd,"F",false,[],Opening(start),july,[]).Single().Amount==sum,
    "Quarterly FD daily accrual equals contract, no early release");
Check(Position(fd,"F",july,2000,0) is { Fresh:0, Due:2000 } &&
    Position(fd,"F",july.AddDays(3),2066,2000) is { Due:0, Unreleased:66, Applied:var d } && d==july,
    "Holiday release, later payment and subsequent unreleased amount");
Check(Position(fd,"F",july,1333,0,1000) is { Fresh:-333,Due:1000 } &&
    Position(fd,"F",july,2000,2000,1600) is { Fresh:-400,Due:-400 }, "Early settlement and excess recovery");
Check(Term(fd,"F",false,[],Opening(start),start.AddYears(1).AddDays(2),[]).Sum(x=>x.Amount)==8000 &&
    Position(fd,"F",start.AddYears(1).AddDays(-1),8000,6000).Due==0 &&
    Position(fd,"F",start.AddYears(1),8000,6000).Due==2000,"March close, April maturity, stop at maturity");
fd.InterestPayableFrequency=13;
fd.CompoundFrequency=3;
fd.MaturityAmount=108243;
Check(Term(fd,"C",false,[],Opening(start),start.AddMonths(6),[]).Last().Target==4040 &&
    Position(fd,"C",july,2000,0).Due==0 && Position(fd,"C",start.AddYears(1),8243,0).Due==8243,
    "Cash certificate compounds only on boundaries and releases at maturity");
fd.CompoundFrequency=1;
Check(Term(fd,"F",false,[],Opening(start),july,[]).Last().Target!=Term(fd,"F",true,[],Opening(start),july,[]).Last().Target,
    "Legacy and monthly-v2 compounding remain distinct");
var rd = new TermDeposit_Master { ValueDate=At(start),MaturityDate=At(july),PeriodInMonths=3,
    DepositAmount=1000,RateOfInterest=12,MaturityAmount=3060 };
TermDeposit_Trn Receipt(int offset) => new() { Trn_Date=At(start.AddMonths(offset)),DepositReceiptAmount=1000,PenalCalculatedAmount=20 };
Check(Term(rd,"R",false,[Receipt(0),Receipt(2)],Opening(start),start.AddMonths(2),[]).Last().Target==10 &&
    Term(rd,"R",false,[Receipt(0),Receipt(1),Receipt(2)],Opening(start),july,[]).Sum(x=>x.Amount)==60 &&
    Position(rd,"R",july.AddDays(-1),60,0).Due==0,"RD instalment dates, missed month, maturity and separate penalties");
var rule = new MemberDepositRule("closing",365,2,6,start,start,null,"through_previous_day");
Deposit_Trn[] movements=[new(){Trn_Date=At(start),Receipt_Amount=10000,Penal_Interest_Calculated_Amount=20},
    new(){Trn_Date=At(start.AddDays(2)),Paid_Amount=5000}];
Deposit_Roi_Templates[] rates=[new(){is_Active=true,Wef=start,Interest_Rate=3.65},
    new(){is_Active=true,Wef=start.AddDays(1),Interest_Rate=7.3}];
var steps=Member(rule,Opening(start),movements,rates,start.AddDays(3)).ToList();
Check(steps.Sum(x=>x.Amount)==4 && Member(rule with { Basis="opening" },Opening(start),movements,rates,start.AddDays(3)).Sum(x=>x.Amount)==4 &&
    Member(rule with { StopExclusive=start.AddDays(2) },Opening(start),movements,rates,july).Sum(x=>x.Amount)==3,
    "Member credits use verified balances, effective rates and stop date");
Check(MemberPosition(Opening(start),[],july,0,steps,false) is { Due:0,Unreleased:4 } &&
    MemberPosition(Opening(start),[],start.AddMonths(6),1,steps,false).Due==3 &&
    MemberPosition(Opening(start),[],july,0,steps,true).Due==4,"Member credit frequency, payment and cancellation");
Check(Member(rule with { Precision=0 },Opening(start),[new(){Trn_Date=At(start),Receipt_Amount=1}],rates,start.AddDays(1)).Single().Amount==0,
    "Zero earning checkpoint");
try { Member(rule,Opening(start),movements,[],july).ToList(); throw new Exception("Missing rate accepted"); }
catch(InvalidOperationException) { Check(true,"Missing effective rate blocks processing"); }

var configured=Opening(start);
configured.Inputs=System.Text.Json.JsonSerializer.Serialize(new { rule });
Check(MemberDepositRule.Read(configured,6)==rule,"Reviewed member rule round trip");
try { MemberDepositRule.Read(configured,12); throw new Exception("Frequency mismatch accepted"); }
catch(InvalidOperationException) { Check(true,"Frequency mismatch blocks processing"); }
var split=Member(rule,Opening(start),movements,rates,start.AddDays(2)).Last();
var resume=Opening(start);
resume.First_Uncovered=split.End;
resume.Exact_Accumulated=split.Exact;
resume.Posted_Target=split.Target;
Check(Member(rule,resume,movements,rates,start.AddDays(3)).Single().Amount==1 &&
    Member(rule with { Basis="opening" },Opening(start),movements,rates,start.AddDays(1)).Single().Amount==0,
    "Balance basis and holiday catch-up from persisted coverage");
var due=start.AddMonths(6);
var credit=Member(rule,Opening(start),movements,rates,due.AddDays(1)).Last();
Check(credit.Start==due && credit.Anchor==due && credit.Target==1 && credit.Amount==1,
    "New credit period resets once at the contractual boundary");
Check(!Term(fd,"C",false,[],Opening(start.AddYears(1)),start.AddYears(1).AddDays(1),[]).Any(),
    "No earnings after maturity");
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
foreach (var branch in new[]{"11005","1429"})
{
    var date = await db.Business_Day.Where(b => b.BrCode==branch && !b.Calendar_Delete && b.Calendar_Status=="E")
        .MaxAsync(b=>b.Calendar_Date);
    var day = DateOnly.FromDateTime(date);
    var book = await work.DepositInterest.ReadAsync(branch,date);
    var data = await work.DepositInterest.MembersAsync(branch,date);
    Check(book.Cutover==null && !await db.Ecs41Cutover.AnyAsync(x=>x.BrCode==branch && x.Enabled)
        && book.DailyIds.Count==0 && !db.ChangeTracker.HasChanges(), $"{branch} disabled and unchanged");
    var templates = await work.EcsRdReceipt.GetPenalTemplatesAsync(book.Accounts.Select(m=>(decimal)m.TDScheme_Id),branch);
    int count=0, stopped=0, skipped=0;
    foreach(var m in book.Accounts)
    {
        if (book.Schemes[m.TDScheme_Id].TDSchemeType!="R") continue;
        var rows=book.Rows[m.TD_Id].ToList();
        var first=DateOnly.FromDateTime(m.ValueDate);
        var end=day.AddDays(1);
        if (m.MaturityDate<=date)
        {
            if(Term(m,"R",false,rows,Opening(day),end,templates).Any()) throw new Exception("Post maturity");
            stopped++;
            continue;
        }
        var received=rows.Sum(t=>(decimal)t.DepositReceiptAmount);
        var reference=new EcsDepositInterestCalculator(m,"R",false,0,received,null).Earned(At(end));
        var result=Term(m,"R",false,rows,Opening(first),end,templates).Sum(x=>x.Amount);
        if(reference!=result || Position(m,"R",day,result,0).Due!=0) throw new Exception("RD mismatch");
        count++;
    }
    var holders = await work.DepositInterest.HoldersAsync(branch,data.Rows.Select(t => t.Mem_Id).Distinct().Take(20).ToArray());
    Check(holders.Count>0,"Branch-scoped member report lookup");
    int tested=0;
    foreach(var g in data.Rows.GroupBy(t=>(t.Mem_Id,t.Deposit_Id)))
    {
        var principal=g.Sum(t=>(decimal)t.Receipt_Amount-(decimal)t.Paid_Amount);
        if(principal<=0) continue;
        var scheme=data.Schemes[g.Key.Deposit_Id];
        var history=data.Rates[g.Key.Deposit_Id];
        var current=history.Where(r=>r.Wef<=day).MaxBy(r=>r.Wef);
        if(current==null || !scheme.Is_Active || scheme.Interest_Calculation_Period<=0){ skipped++;continue; }
        // A synthetic rule and fresh anchor exercise the calculation, never the enrolment path.
        var sample=rule with { CreditAnchor=day,QualifiesFrom=day,Months=scheme.Interest_Calculation_Period };
        decimal expected=decimal.Round(principal*(decimal)current.Interest_Rate/36500m,2,MidpointRounding.AwayFromZero);
        if(Member(sample,Opening(day),g,history,day.AddDays(1)).Single().Amount!=expected) throw new Exception("Member mismatch");
        tested++;
    }
    Check(!await db.EcsInterestCoverage.AnyAsync(c=>c.BrCode==branch) &&
        !await db.EcsInterestEvent.AnyAsync(e=>e.BrCode==branch), $"{branch} no opening or posting data");
    Check(tested>0 && !db.ChangeTracker.HasChanges(),$"{branch} {day:yyyy-MM-dd} RD {count}, matured {stopped}, member examples {tested}, inactive/unconfigured {skipped}");
}
await tx.RollbackAsync();

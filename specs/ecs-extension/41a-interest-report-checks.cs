#:project ../../Infin8.Coapp.UI/Infin8.Coapp.UI.csproj
#:sdk Microsoft.NET.Sdk.Web
#:property NuGetAudit=false
#:property PublishAot=false
// dotnet run --file specs/ecs-extension/41a-interest-report-checks.cs
// Optional --ecs-test uses local PGUSER, PGPASSWORD and PGPORT in a read-only transaction.
using Infin8.Coapp.BusinessLogic;
using Infin8.Coapp.Models;
using Infin8.Coapp.Repository;
using Infin8.Coapp.Dto;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Infin8.Coapp.Utility;
using Infin8.Coapp.Reporting;
using Infin8.Coapp.UI.Client.Components.MemberDashboard;
using Infin8.Coapp.UI.Controllers;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.IO.Compression;
using System.Xml.Linq;

static void Check(bool ok, string description)
{
    if (!ok) throw new InvalidOperationException(description);
    Console.WriteLine("PASS " + description);
}

var march=new DateOnly(2027,3,31);
var april=march.AddDays(1);
var stream=new EcsInterestCoverage { Stream_Id=1, Head="ordinary", Account_Id=42, Member_Id=9,
    Product="LOAN", Reconciled_By=2, Direction="receivable" };
EcsInterestEvent Entry(long id,string kind,decimal amount,DateOnly day,DateOnly due) =>
    new() { Event_Id=id,Stream_Id=1,BusinessDate=day,Kind=kind,Amount=amount,Due_Date=due,Overdue_Date=due.AddDays(1) };
var adjustment=Entry(3,"correction",-2,march,march);
adjustment.Corrects=1;
var events=new[]{Entry(1,"opening",100,march.AddDays(-10),march.AddDays(-9)),
    Entry(2,"earning",30,march,april),adjustment,Entry(4,"earning",7,april,april)};
var allocations=new[]{new EcsInterestAllocation { Stream_Id=1, Event_Id=1, Allocation_Id=11, Kind="settlement",Amount=40,Effective_Date=march },
    new EcsInterestAllocation { Stream_Id=1, Event_Id=1, Allocation_Id=12, Kind="reversal",Reverses=11,Effective_Date=april }};
var history=new LoanInterestHistory([stream],events.ToLookup(e=>e.Stream_Id),allocations.ToLookup(a=>a.Stream_Id));
var loan=EcsDepositInterestHandler.LoanBalance(stream,history,march,88,19);
Check(loan.Balanced && loan.Opening==100 && loan.Earned==30 && loan.Adjusted==-2 && loan.Settled==40,"ledger bridge and signed adjustments");
Check(loan.Due==58 && loan.Overdue==58 && loan.Unreleased==30 && loan.Projected==19,"future estimates and overdue subset excluded from unpaid");
var next=EcsDepositInterestHandler.LoanBalance(stream,history,april,135,0);
Check(next.Balanced && next.Opening==88 && next.Settled==-40 && next.Due==135 && next.Overdue==98,"April release and reversal preserve March closing");
Check(!(loan with { Ledger=89 }).Balanced && (loan with { Ledger=-3 }).Credit==3,"discrepancy and credit are visible");
var dcb=new rptLoanDCB { IntColl_Amt=40, CurrIntDem=30, ArrIntDem=100 };
EcsDepositInterestHandler.ApplyDue(dcb,loan,null);
Check(dcb.IntBal==58 && dcb.TotalIntDem==98 && dcb.CurrIntDem==-2,"DCB ignores unreleased earnings");
var through=march.ToDateTime(TimeOnly.MinValue);
var fd=new DepositInterestLine(12,"T12",9,"Test","F","Fixed",through.AddYears(-1),through.AddDays(1),
    5,1,2,"contract",null,100,0,100,null) { OpeningUnpaid=90,PeriodEarnings=10,Adjustments=0,PeriodPaid=0,Payable=0,Unreleased=100 };
var saved=new DepositSchedule(through.AddDays(-1),through,1,true,[fd])
    { MemberDeposits=[new(9,1,10,32,-2,10,30,20,10),new(9,2,5,5,0,10,0,0,0)] };
var penalty=EcsDepositInterestHandler.AssessedPenalty("D",9,1,through,
    [(through.AddMonths(-14),null,10,0),(through,null,5,4),(through.AddDays(1),null,100,0)]);
Check(penalty is { Balanced:true, Due:11, Opening:10, Earned:5, Settled:4 },"March penalty excludes April assessments");
saved=saved with { Penalties=[penalty!] };
var payload=JsonSerializer.Serialize(saved);
var rows=saved.Balances().ToList();
Check(rows.All(x=>x.Balanced) && rows.Sum(x=>x.Ledger)==130 && rows.Sum(x=>x.Due)==20,"holiday schedule includes settled scheme and unreleased FD");
Check(JsonSerializer.Deserialize<DepositSchedule>(payload)!.Balances().SequenceEqual(rows),"immutable schedule round trip");
var review=new InterestReview([loan],new(42,30,0,0,0,-2,april),new(through,[new("ordinary",100,30,-2,40,88)],1,2,130));
foreach(var format in new[]{"pdf","xlsx"})
{
    var exporter=new TermDepositStatement(format,"Test",null,"Interest reconciliation","March","1429");
    var bytes=exporter.Interest(saved,review);
    Check(bytes.Length>300 && Encoding.ASCII.GetString(bytes,0,2)==(format=="pdf" ? "%P" : "PK"),format+" generated");
    if(format=="xlsx")
    {
        using var zip=new ZipArchive(new MemoryStream(bytes));
        var xml=string.Join("",zip.Entries.Where(e=>e.Name.EndsWith(".xml")).Select(e=>{using var reader=new StreamReader(e.Open());return reader.ReadToEnd();}));
        Check(xml.Contains("LOAN 42") && xml.Contains("FD 12") && xml.Contains("D 1") && xml.Contains("Unreleased"),"workbook contains separate products and allocations");
    }
    Check(JsonSerializer.Serialize(saved)==payload,"print leaves saved figures unchanged");
}

await using (var services=new ServiceCollection().AddLogging().BuildServiceProvider())
await using (var renderer=new HtmlRenderer(services,services.GetRequiredService<ILoggerFactory>()))
{
    var html=await renderer.Dispatcher.InvokeAsync(async ()=>
    {
        var table=await renderer.RenderComponentAsync<InterestBalances>(ParameterView.FromDictionary(
            new Dictionary<string,object?> { ["Rows"]=rows.Append(loan).ToList() }));
        return table.ToHtmlString();
    });
    Check(html.Contains("Unreleased") && html.Contains("Projected") && html.Contains("LOAN") && html.Contains("FD"),
        "Blazor balance table renders deposit and loan allocations");
}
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
    var day=DateOnly.FromDateTime(asOf);
    var service=new EcsDepositInterestHandler(work);
    Check(!await db.Ecs41Cutover.AnyAsync(c=>c.BrCode==branch && c.Enabled),$"{branch} disabled");
    var audit=await service.ReviewAsync(branch,asOf);
    Check(audit.Loans.Count==0 && audit.Day==null,$"{branch} legacy report gating");
    var books=await work.DepositInterest.LoanBooksAsync(branch,day,null);
    var covered=await work.DepositInterest.CoveredLoansAsync(branch,day);
    var projections=await work.DepositInterest.EstimatesAsync(branch,day);
    Check(covered.Length==0 && projections.Count==0,$"{branch} verified ledgers {books.Count}, no active coverage or projections");
    if(books.Count>0)
    {
        var sample=books.First();
        var actual=await db.Loan_Trn.AsNoTracking().Where(t=>t.BrCode==branch && t.Loan_Id==sample.Account &&
            !t.TrnTr_Delete && t.Voc_Status=="V" && t.Trn_Date<asOf.AddDays(1)).ToListAsync();
        Check(sample.Ordinary==actual.Sum(t=>(decimal)t.IntCalc_Amt-(decimal)t.IntColl_Amt) &&
            sample.Penal==actual.Sum(t=>(decimal)t.PICalc_Amt-(decimal)t.PIColl_Amt),$"{branch} independent ordinary and penal totals");
        var dashboard=await new DashboardMemberHandler(work).GetLoanLedger(sample.Account,asOf.AddMonths(-1),asOf,branch);
        Check(dashboard.Interest?.Count==0,$"{branch} legacy member ledger");
    }
    var schedule=await service.ScheduleAsync(branch,asOf);
    Check(schedule.MemberDeposits==null && JsonSerializer.Serialize(schedule)==JsonSerializer.Serialize(await service.ScheduleAsync(branch,asOf)),
        $"{branch} unchanged legacy schedule, {schedule.Lines.Count} deposits");
    foreach(var stamp in await service.HistoryAsync(branch))
    {
        var archived=await service.ScheduleAsync(branch,stamp);
        Check(archived.Saved && archived.BusinessDate==stamp,$"{branch} archived schedule {stamp:yyyy-MM-dd}");
    }
    await service.LaterMembersAsync(branch,saved,asOf);
    var controller=new EcsDepositInterestController(service,new GeneralHandler(work)) {
        ControllerContext=new ControllerContext { HttpContext=new DefaultHttpContext {
            User=new ClaimsPrincipal(new ClaimsIdentity(new Claim[]{ new(ClaimTypes.Role,"Checker"),
                new("BrCode",branch),new("CurrentDate",asOf.ToString("O")) },"fixture")) } } };
    if(await service.IsEcs(branch))
    {
        Check(await controller.Read(asOf,null) is OkObjectResult,$"{branch} authenticated interest response");
        Check(await controller.Read(asOf.AddDays(1),null) is BadRequestObjectResult,$"{branch} future date refused");
        Check(await controller.Read(asOf,"xlsx") is FileContentResult file && file.FileContents.Length>300,$"{branch} controller export");
        var request=new CatalogueReportRequest { ReportId=20,LoanType=1,To=asOf };
        var overdue=await new CatalogueReportHandler(work).Outstanding(request,branch);
        Check(overdue.All(x=>x.Prl_OD>0 || x.Int_Bal>0 || x.IOD_Bal>0 || x.PI_Bal>0),$"{branch} legacy overdue list");
    }
    else Check(await controller.Read(asOf,null) is ForbidResult,$"{branch} non-ECS access denied");
    Check(!db.ChangeTracker.HasChanges(),$"{branch} no pending changes");
}
await tx.RollbackAsync();
